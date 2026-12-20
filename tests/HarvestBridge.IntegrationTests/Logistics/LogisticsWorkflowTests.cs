using System.Globalization;
using System.Net;
using System.Text.Json;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Logistics;

public sealed class LogisticsWorkflowTests
{
    [Fact]
    public async Task Real_HTTP_modules_complete_pooled_booking_storage_dispatch_and_buyer_receipts()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        var shipment = await ConfirmAsync(api);
        await api.InspectAsync(async db =>
        {
            var trip = await db.Trips.SingleAsync(t => t.Id == api.TripId);
            Assert.Equal(880000L, trip.UsedGrossG);
            Assert.Equal(40, trip.UsedCrates);
            Assert.Equal(4000m, trip.CommittedFareBdt);
            var day = await db.BayDays.SingleAsync(d => d.Id == api.DayId);
            Assert.Equal(330000L, day.UsedGrossG);
            Assert.Equal(15, day.UsedCrates);
            Assert.Equal(2, await db.StorageReservations.CountAsync());
            Assert.Equal(100000L, await db.Lots.SumAsync(l => l.AvailableG));
            return true;
        });
        await ReadyForDispatchAsync(api, shipment);
        using var transport = await api.BrowserAsync("transport");
        var dispatched = await transport.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/dispatch", HttpStatusCode.OK,
            new { }, await TripTagAsync(transport, api.TripId));
        Assert.Equal("Dispatched", dispatched.Text("status"));
        var completed = await transport.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/complete", HttpStatusCode.OK,
            new { }, dispatched.RequiredTag);
        Assert.Equal("Completed", completed.Text("status"));
        // Closing the physical journey keeps saved dispatch evidence available for later receipts.
        var receipts = await ReceiveAsync(api, shipment);
        Assert.Equal("47250.00", receipts.A.Text("dueAtIssue"));
        Assert.Equal("28800.00", receipts.B.Text("dueAtIssue"));
        await api.InspectAsync(async db =>
        {
            Assert.Equal("Completed", await db.Set<SalesPlan>().Select(p => p.State).SingleAsync());
            Assert.Equal(5, await db.HandlingEvents.CountAsync(e => e.Kind == "Received"));
            var actors = await (from e in db.HandlingEvents
                                join line in db.Set<OrderLine>() on e.OrderLineId equals line.Id
                                join order in db.Set<SalesOrder>() on line.OrderId equals order.Id
                                where e.Kind == "Received"
                                select new { e.ActorId, order.BuyerId }).ToArrayAsync();
            Assert.All(actors, row => Assert.Equal(row.BuyerId, row.ActorId));
            Assert.Equal(0L, await db.BayDays.Where(d => d.Id == api.DayId).Select(d => d.UsedGrossG).SingleAsync());
            return true;
        });
    }

    [Fact]
    public async Task Operational_routes_require_current_provider_membership_and_ordered_handoffs()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        var shipment = await ConfirmAsync(api);
        using var stranger = await api.BrowserAsync("other-transport");
        using var foreignStorage = await api.BrowserAsync("other-storage");
        using var buyer = await api.BrowserAsync("buyer");
        using var anonymous = await api.BrowserAsync();
        using var storage = await api.BrowserAsync("storage");
        using var transport = await api.BrowserAsync("transport");
        var cashLine = shipment.A.Lines.Single(l => l.LotId == api.LotIds[0]);
        await stranger.SendAsync(HttpMethod.Post, $"order-lines/{cashLine.Id}/collection", HttpStatusCode.Forbidden, new { });
        await buyer.SendAsync(HttpMethod.Post, $"order-lines/{cashLine.Id}/collection", HttpStatusCode.Forbidden, new { });
        await anonymous.SendAsync(HttpMethod.Post, $"order-lines/{cashLine.Id}/collection", HttpStatusCode.Unauthorized, new { });
        var intake = await IntakeBodyAsync(storage, api, shipment.B.Lines[0].Id);
        await foreignStorage.SendAsync(HttpMethod.Post, $"order-lines/{shipment.B.Lines[0].Id}/storage-intake",
            HttpStatusCode.Forbidden, intake);
        await storage.SendAsync(HttpMethod.Post, $"order-lines/{shipment.B.Lines[0].Id}/storage-intake",
            HttpStatusCode.Conflict, intake);
        await storage.SendAsync(HttpMethod.Post, $"order-lines/{shipment.B.Lines[0].Id}/storage-release",
            HttpStatusCode.Conflict, new { });
        await transport.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/dispatch", HttpStatusCode.Conflict,
            new { }, await TripTagAsync(transport, api.TripId));
        Assert.Equal(0, await api.InspectAsync(db => db.HandlingEvents.CountAsync()));
    }

    [Fact]
    public async Task Collection_waits_for_the_real_settlement_advance_and_replays_only_once()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        var shipment = await ConfirmAsync(api);
        var line = shipment.A.Lines.Single(l => l.LotId == api.LotIds[1]);
        using var transport = await api.BrowserAsync("transport");
        using var coordinator = await api.BrowserAsync("coordinator");
        var path = $"order-lines/{line.Id}/collection";
        var denied = await transport.SendAsync(HttpMethod.Post, path, HttpStatusCode.Conflict, new { });
        Assert.Equal("advance_required", denied.Text("code"));
        await PayAdvanceAsync(coordinator, shipment.A.Id, line);
        var key = Guid.NewGuid();
        var first = await transport.SendAsync(HttpMethod.Post, path, HttpStatusCode.OK, new { }, key: key);
        var second = await transport.SendAsync(HttpMethod.Post, path, HttpStatusCode.OK, new { }, key: key);
        Assert.Equal(first.Body.GetRawText(), second.Body.GetRawText());
        await api.InspectAsync(async db =>
        {
            Assert.Equal(1, await db.HandlingEvents.CountAsync(e => e.OrderLineId == line.Id && e.Kind == "Collected"));
            Assert.Equal("Collected", await db.LotAllocations.Where(a => a.OrderLineId == line.Id).Select(a => a.State).SingleAsync());
            Assert.Equal("Collected", await db.TripReservations.Where(r => r.OrderLineId == line.Id).Select(r => r.State).SingleAsync());
            db.ProviderStaff.Remove(await db.ProviderStaff.SingleAsync(s => s.ProviderId == 1 && s.UserId == api.UserId("transport")));
            await db.SaveChangesAsync();
            return true;
        });
        // A stored command result never bypasses a later membership revocation.
        await transport.SendAsync(HttpMethod.Post, path, HttpStatusCode.Forbidden, new { }, key: key);
    }

    [Fact]
    public async Task Cancellation_retains_physical_custody_then_return_restores_inventory_exactly_once()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        var shipment = await ConfirmAsync(api);
        using var transport = await api.BrowserAsync("transport");
        using var coordinator = await api.BrowserAsync("coordinator");
        var line = shipment.A.Lines.Single(l => l.LotId == api.LotIds[0]);
        await transport.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/collection", HttpStatusCode.OK, new { });
        var plan = await coordinator.SendAsync(HttpMethod.Get, $"plans/{shipment.PlanId}", HttpStatusCode.OK);
        var cancellation = await coordinator.SendAsync(HttpMethod.Post, $"plans/{shipment.PlanId}/cancel", HttpStatusCode.OK,
            new { reason = "The pooled shipment was cancelled before dispatch." }, plan.RequiredTag);
        Assert.Equal("CancelPending", cancellation.Text("state"));
        await transport.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/dispatch", HttpStatusCode.Conflict,
            new { }, await TripTagAsync(transport, api.TripId));
        var returnBody = new { evidence = "Farmer signed for the complete returned line at the collection gate." };
        var key = Guid.NewGuid();
        var returned = await transport.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/physical-return",
            HttpStatusCode.OK, returnBody, key: key);
        var replay = await transport.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/physical-return",
            HttpStatusCode.OK, returnBody, key: key);
        Assert.Equal(returned.Body.GetRawText(), replay.Body.GetRawText());
        var naturalReplay = await transport.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/physical-return",
            HttpStatusCode.OK, returnBody);
        Assert.Equal(returned.Body.GetRawText(), naturalReplay.Body.GetRawText());
        await transport.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/physical-return",
            HttpStatusCode.Conflict, new { evidence = "A different handover account cannot replace recorded evidence." });
        await api.InspectAsync(async db =>
        {
            Assert.Equal("Cancelled", await db.Set<SalesPlan>().Select(p => p.State).SingleAsync());
            Assert.Equal(900000L, await db.Lots.SumAsync(l => l.AvailableG));
            Assert.Equal(0L, await db.Trips.Select(t => t.UsedGrossG).SingleAsync());
            Assert.Equal(0, await db.Trips.Select(t => t.UsedCrates).SingleAsync());
            Assert.Equal(1, await db.HandlingEvents.CountAsync(e => e.Kind == "Returned"));
            Assert.Equal("Returned", await db.LotAllocations.Where(a => a.OrderLineId == line.Id).Select(a => a.State).SingleAsync());
            Assert.Equal(2, await db.Set<Cancellation>().CountAsync());
            return true;
        });
        var closed = await coordinator.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/cancel", HttpStatusCode.OK,
            new { reason = "All plan cancellations and physical returns are complete." },
            await TripTagAsync(coordinator, api.TripId));
        Assert.Equal("Cancelled", closed.Text("status"));
    }

    [Fact]
    public async Task Intake_rejects_wrong_profile_or_failed_checklist_before_recording_custody()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        var shipment = await ConfirmAsync(api);
        using var transport = await api.BrowserAsync("transport");
        using var storage = await api.BrowserAsync("storage");
        var line = shipment.B.Lines.Single(l => l.LotId == api.LotIds[0]);
        await transport.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/collection", HttpStatusCode.OK, new { });
        var body = await IntakeBodyAsync(storage, api, line.Id);
        await storage.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/storage-intake", HttpStatusCode.Conflict,
            body with { ProfileId = api.ProfileId + 1000 });
        await storage.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/storage-intake", HttpStatusCode.Conflict,
            body with { Answers = body.Answers.Select((a, i) => a with { Passed = i != 0 }).ToArray() });
        Assert.Equal(0, await api.InspectAsync(db => db.HandlingEvents.CountAsync(e => e.Kind == "InStorage")));
        await storage.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/storage-intake", HttpStatusCode.OK, body);
        await transport.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/dispatch", HttpStatusCode.Conflict,
            new { }, await TripTagAsync(transport, api.TripId));
        await storage.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/storage-release", HttpStatusCode.OK, new { });
        Assert.Equal(110000L, await api.InspectAsync(db => db.BayDays.Where(d => d.Id == api.DayId).Select(d => d.UsedGrossG).SingleAsync()));
    }

    [Fact]
    public async Task Exceptional_dispatched_trip_closure_ends_tracking_and_preserves_receipt_eligibility()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        var shipment = await ConfirmAsync(api);
        await ReadyForDispatchAsync(api, shipment);
        using var transport = await api.BrowserAsync("transport");
        using var coordinator = await api.BrowserAsync("coordinator");
        using var driver = await api.BrowserAsync("driver");
        var dispatched = await transport.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/dispatch", HttpStatusCode.OK,
            new { }, await TripTagAsync(transport, api.TripId));
        var session = await driver.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/tracking-sessions",
            HttpStatusCode.Created, new { });
        await coordinator.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/cancel", HttpStatusCode.OK,
            new
            {
                reason = "Journey closed exceptionally; delivered cargo awaits buyer checks.",
                dispositions = new[] { new { planId = shipment.PlanId, disposition = "Both buyers will record their actual receipts." } }
            }, dispatched.RequiredTag);
        var position = await coordinator.SendAsync(HttpMethod.Get, $"trips/{api.TripId}/latest-position", HttpStatusCode.OK);
        Assert.False(position.Body.GetProperty("available").GetBoolean());
        Assert.False(position.Body.TryGetProperty("latitude", out _));
        await driver.SendAsync(HttpMethod.Post, $"tracking-sessions/{session.Text("sessionId")}/fixes",
            HttpStatusCode.Conflict, new
            {
                sampleId = Guid.NewGuid(),
                capturedAtUtc = Now(),
                latitude = 23.8103,
                longitude = 90.4125,
                accuracyM = 12.0
            });
        await ReceiveAsync(api, shipment);
        await api.InspectAsync(async db =>
        {
            Assert.Equal(5, await db.HandlingEvents.CountAsync(e => e.Kind == "Dispatched"));
            Assert.Equal(5, await db.HandlingEvents.CountAsync(e => e.Kind == "Received"));
            Assert.All(await db.TrackingSessions.ToArrayAsync(), row => Assert.NotNull(row.EndedAtUtc));
            Assert.Equal("Completed", await db.Set<SalesPlan>().Select(p => p.State).SingleAsync());
            Assert.Equal("Cancelled", await db.Trips.Select(t => t.Status).SingleAsync());
            Assert.Contains(await db.Set<PlanEvent>().ToArrayAsync(), e => e.Kind == "Resolution");
            return true;
        });
    }

    [Fact]
    public async Task Cancelling_one_plan_preserves_the_other_plan_on_the_same_trip()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        using var coordinator = await api.BrowserAsync("coordinator");
        using var transport = await api.BrowserAsync("transport");
        using var storage = await api.BrowserAsync("storage");
        using var buyerA = await api.BrowserAsync("buyer");
        using var buyerB = await api.BrowserAsync("buyer-b");
        object Line(long lotId, long netG, long grossG, int crates, decimal? fee = null) => new
        {
            lotId,
            netG,
            grossG,
            crates,
            storageDays = fee.HasValue ? new[] { new { bayDayId = api.DayId, feeBdt = fee.Value } } : Array.Empty<object>()
        };
        async Task<(long Plan, ShipmentOrder Order)> Confirm(long requestId, decimal fare, LogisticsBrowser buyer, object[] lines)
        {
            await coordinator.SendAsync(HttpMethod.Post, $"requests/{requestId}/claim", HttpStatusCode.OK,
                new { }, await coordinator.RequestTagAsync(requestId));
            var draft = await coordinator.SendAsync(HttpMethod.Post, "plans", HttpStatusCode.Created,
                new { tripId = api.TripId, requestIds = new[] { requestId } });
            var planId = long.Parse(draft.Text("planId"), CultureInfo.InvariantCulture);
            var offer = await transport.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/fare-offers", HttpStatusCode.Created,
                new { planId, expectedRevision = 0, amountBdt = fare });
            var current = await coordinator.SendAsync(HttpMethod.Get, $"plans/{planId}", HttpStatusCode.OK);
            var quote = await coordinator.SendAsync(HttpMethod.Post, $"plans/{planId}/quote-rounds", HttpStatusCode.Created,
                new { fareOfferId = offer.Text("fareOfferId"), requests = new[] { new { requestId, lines } } }, current.RequiredTag);
            var quoteId = quote.Body.GetProperty("quotes")[0].GetProperty("quoteVersionId").GetString();
            await buyer.SendAsync(HttpMethod.Post, $"quote-versions/{quoteId}/accept", HttpStatusCode.Created, new { });
            var confirmed = await coordinator.SendAsync(HttpMethod.Post, $"plans/{planId}/confirm", HttpStatusCode.Created,
                new { round = quote.Body.GetProperty("round").GetInt32() }, quote.RequiredTag);
            var orderId = long.Parse(confirmed.Body.GetProperty("orders")[0].GetProperty("orderId").GetString()!, CultureInfo.InvariantCulture);
            var order = await buyer.SendAsync(HttpMethod.Get, $"orders/{orderId}", HttpStatusCode.OK);
            return (planId, new ShipmentOrder(orderId, order.Body.GetProperty("lines").EnumerateArray().Select(row => new ShipmentLine(
                long.Parse(row.GetProperty("orderLineId").GetString()!, CultureInfo.InvariantCulture),
                long.Parse(row.GetProperty("lotId").GetString()!, CultureInfo.InvariantCulture),
                long.Parse(row.GetProperty("netG").GetString()!, CultureInfo.InvariantCulture),
                decimal.Parse(row.GetProperty("advanceDueBdt").GetString()!, CultureInfo.InvariantCulture))).ToArray()));
        }
        var a = await Confirm(api.RequestAId, 2500m, buyerA,
        [
            Line(api.LotIds[0], 200000, 220000, 10),
            Line(api.LotIds[1], 150000, 164000, 7),
            Line(api.LotIds[2], 150000, 166000, 8)
        ]);
        var b = await Confirm(api.RequestBId, 1500m, buyerB,
        [
            Line(api.LotIds[0], 200000, 220000, 10, 200m),
            Line(api.LotIds[1], 100000, 110000, 5, 100m)
        ]);
        var currentA = await coordinator.SendAsync(HttpMethod.Get, $"plans/{a.Plan}", HttpStatusCode.OK);
        var cancelled = await coordinator.SendAsync(HttpMethod.Post, $"plans/{a.Plan}/cancel", HttpStatusCode.OK,
            new { reason = "Only this buyer's independent plan was cancelled before collection." }, currentA.RequiredTag);
        Assert.Equal("Cancelled", cancelled.Text("state"));
        await api.InspectAsync(async db =>
        {
            var trip = await db.Trips.SingleAsync();
            Assert.Equal(330000L, trip.UsedGrossG);
            Assert.Equal(15, trip.UsedCrates);
            Assert.Equal(1500m, trip.CommittedFareBdt);
            Assert.Equal("Confirmed", await db.Set<SalesPlan>().Where(p => p.Id == b.Plan).Select(p => p.State).SingleAsync());
            Assert.Equal(600000L, await db.Lots.SumAsync(l => l.AvailableG));
            Assert.Equal(330000L, await db.BayDays.Select(d => d.UsedGrossG).SingleAsync());
            return true;
        });
        foreach (var line in b.Order.Lines)
        {
            if (line.Advance > 0m) await PayAdvanceAsync(coordinator, b.Order.Id, line);
            await transport.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/collection", HttpStatusCode.OK, new { });
            await storage.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/storage-intake", HttpStatusCode.OK,
                await IntakeBodyAsync(storage, api, line.Id));
            await storage.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/storage-release", HttpStatusCode.OK, new { });
        }
        await transport.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/dispatch", HttpStatusCode.OK,
            new { }, await TripTagAsync(transport, api.TripId));
        await buyerB.SendAsync(HttpMethod.Post, $"orders/{b.Order.Id}/receipts", HttpStatusCode.Created,
            new { lines = b.Order.Lines.Select(line => new { orderLineId = line.Id, deliveredG = line.NetG, acceptedG = line.NetG }).ToArray() });
        await api.InspectAsync(async db =>
        {
            Assert.Equal(2, await db.HandlingEvents.CountAsync(e => e.Kind == "Dispatched"));
            Assert.Equal("Cancelled", await db.Set<SalesPlan>().Where(p => p.Id == a.Plan).Select(p => p.State).SingleAsync());
            Assert.Equal("Completed", await db.Set<SalesPlan>().Where(p => p.Id == b.Plan).Select(p => p.State).SingleAsync());
            return true;
        });
    }

    internal static async Task<ConfirmedShipment> ConfirmAsync(LogisticsApi api)
    {
        using var coordinator = await api.BrowserAsync("coordinator");
        using var transport = await api.BrowserAsync("transport");
        using var buyerA = await api.BrowserAsync("buyer");
        using var buyerB = await api.BrowserAsync("buyer-b");
        foreach (var requestId in new[] { api.RequestAId, api.RequestBId })
            await coordinator.SendAsync(HttpMethod.Post, $"requests/{requestId}/claim", HttpStatusCode.OK,
                new { }, await coordinator.RequestTagAsync(requestId));
        var draft = await coordinator.SendAsync(HttpMethod.Post, "plans", HttpStatusCode.Created,
            new { tripId = api.TripId, requestIds = new[] { api.RequestAId, api.RequestBId } });
        var planId = long.Parse(draft.Text("planId"), CultureInfo.InvariantCulture);
        var fare = await transport.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/fare-offers", HttpStatusCode.Created,
            new { planId, expectedRevision = 0, amountBdt = 4000m });
        var current = await coordinator.SendAsync(HttpMethod.Get, $"plans/{planId}", HttpStatusCode.OK);
        object Line(long lotId, long net, long gross, int crates, decimal? storageFee = null) => new
        {
            lotId,
            netG = net,
            grossG = gross,
            crates,
            storageDays = storageFee.HasValue
                ? new[] { new { bayDayId = api.DayId, feeBdt = storageFee.Value } }
                : Array.Empty<object>()
        };
        var quote = await coordinator.SendAsync(HttpMethod.Post, $"plans/{planId}/quote-rounds", HttpStatusCode.Created,
            new
            {
                fareOfferId = fare.Text("fareOfferId"),
                requests = new[]
                {
                    new { requestId = api.RequestAId, lines = new[]
                    {
                        Line(api.LotIds[0], 200000, 220000, 10),
                        Line(api.LotIds[1], 150000, 164000, 7),
                        Line(api.LotIds[2], 150000, 166000, 8)
                    } },
                    new { requestId = api.RequestBId, lines = new[]
                    {
                        Line(api.LotIds[0], 200000, 220000, 10, 200m),
                        Line(api.LotIds[1], 100000, 110000, 5, 100m)
                    } }
                }
            }, current.RequiredTag);
        foreach (var item in quote.Body.GetProperty("quotes").EnumerateArray())
        {
            var buyer = item.GetProperty("requestId").GetString() == api.RequestAId.ToString(CultureInfo.InvariantCulture)
                ? buyerA : buyerB;
            await buyer.SendAsync(HttpMethod.Post, $"quote-versions/{item.GetProperty("quoteVersionId").GetString()}/accept",
                HttpStatusCode.Created, new { });
        }
        var confirmed = await coordinator.SendAsync(HttpMethod.Post, $"plans/{planId}/confirm", HttpStatusCode.Created,
            new { round = quote.Body.GetProperty("round").GetInt32() }, quote.RequiredTag);
        async Task<ShipmentOrder> Read(long requestId, LogisticsBrowser buyer)
        {
            var id = confirmed.Body.GetProperty("orders").EnumerateArray()
                .Single(row => row.GetProperty("requestId").GetString() == requestId.ToString(CultureInfo.InvariantCulture))
                .GetProperty("orderId").GetString()!;
            var detail = await buyer.SendAsync(HttpMethod.Get, $"orders/{id}", HttpStatusCode.OK);
            return new ShipmentOrder(long.Parse(id, CultureInfo.InvariantCulture),
                detail.Body.GetProperty("lines").EnumerateArray().Select(row => new ShipmentLine(
                    long.Parse(row.GetProperty("orderLineId").GetString()!, CultureInfo.InvariantCulture),
                    long.Parse(row.GetProperty("lotId").GetString()!, CultureInfo.InvariantCulture),
                    long.Parse(row.GetProperty("netG").GetString()!, CultureInfo.InvariantCulture),
                    decimal.Parse(row.GetProperty("advanceDueBdt").GetString()!, CultureInfo.InvariantCulture))).ToArray());
        }
        return new ConfirmedShipment(planId, await Read(api.RequestAId, buyerA), await Read(api.RequestBId, buyerB));
    }

    internal static async Task ReadyForDispatchAsync(LogisticsApi api, ConfirmedShipment shipment)
    {
        using var coordinator = await api.BrowserAsync("coordinator");
        using var transport = await api.BrowserAsync("transport");
        using var storage = await api.BrowserAsync("storage");
        foreach (var order in new[] { shipment.A, shipment.B })
            foreach (var line in order.Lines)
            {
                if (line.Advance > 0m) await PayAdvanceAsync(coordinator, order.Id, line);
                await transport.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/collection", HttpStatusCode.OK, new { });
            }
        foreach (var line in shipment.B.Lines)
        {
            await storage.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/storage-intake", HttpStatusCode.OK,
                await IntakeBodyAsync(storage, api, line.Id));
            await storage.SendAsync(HttpMethod.Post, $"order-lines/{line.Id}/storage-release", HttpStatusCode.OK, new { });
        }
    }

    internal static Task<LogisticsReply> PayAdvanceAsync(LogisticsBrowser coordinator, long orderId, ShipmentLine line) =>
        coordinator.SendAsync(HttpMethod.Post, $"orders/{orderId}/payments", HttpStatusCode.Created,
            new
            {
                kind = "Advance",
                method = "Cash",
                reference = "LOGISTICS-ADVANCE-" + line.Id,
                amount = line.Advance,
                occurredAtUtc = Now(),
                orderLineId = line.Id
            });

    internal static async Task<(LogisticsReply A, LogisticsReply B)> ReceiveAsync(LogisticsApi api, ConfirmedShipment shipment)
    {
        using var buyerA = await api.BrowserAsync("buyer");
        using var buyerB = await api.BrowserAsync("buyer-b");
        async Task<LogisticsReply> Issue(LogisticsBrowser buyer, ShipmentOrder order) =>
            await buyer.SendAsync(HttpMethod.Post, $"orders/{order.Id}/receipts", HttpStatusCode.Created,
                new { lines = order.Lines.Select(line => new { orderLineId = line.Id, deliveredG = line.NetG, acceptedG = line.NetG }).ToArray() });
        var first = await Issue(buyerA, shipment.A);
        var second = await Issue(buyerB, shipment.B);
        return (
            await buyerA.SendAsync(HttpMethod.Get, $"orders/{shipment.A.Id}/receipts/{first.Text("receiptId")}", HttpStatusCode.OK),
            await buyerB.SendAsync(HttpMethod.Get, $"orders/{shipment.B.Id}/receipts/{second.Text("receiptId")}", HttpStatusCode.OK));
    }

    internal static async Task<string> TripTagAsync(LogisticsBrowser browser, long tripId)
    {
        var result = await browser.SendAsync(HttpMethod.Get, "trips", HttpStatusCode.OK);
        return result.Body.GetProperty("items").EnumerateArray()
            .Single(t => t.GetProperty("tripId").GetString() == tripId.ToString(CultureInfo.InvariantCulture))
            .GetProperty("etag").GetString()!;
    }

    internal static async Task<IntakeBody> IntakeBodyAsync(LogisticsBrowser storage, LogisticsApi api, long lineId)
    {
        var arrivals = await storage.SendAsync(HttpMethod.Get, $"storage-bays/{api.BayId}/arrivals", HttpStatusCode.OK);
        var row = arrivals.Body.GetProperty("items").EnumerateArray()
            .Single(r => r.GetProperty("orderLineId").GetString() == lineId.ToString(CultureInfo.InvariantCulture));
        return new IntakeBody(long.Parse(row.GetProperty("profileId").GetString()!, CultureInfo.InvariantCulture),
            row.GetProperty("checklist").EnumerateArray().Select(q => new Answer(q.GetString()!, true)).ToArray());
    }

    private static DateTime Now() =>
        new(DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond * TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);

    internal sealed record ConfirmedShipment(long PlanId, ShipmentOrder A, ShipmentOrder B);
    internal sealed record ShipmentOrder(long Id, ShipmentLine[] Lines);
    internal sealed record ShipmentLine(long Id, long LotId, long NetG, decimal Advance);
    internal sealed record IntakeBody(long ProfileId, Answer[] Answers);
    internal sealed record Answer(string Question, bool Passed);
}