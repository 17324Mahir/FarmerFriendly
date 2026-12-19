using HarvestBridge.BLL.Services.Marketplace;
using System.Net;
using System.Text.Json;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.DAL.Model;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Sales;

public sealed class SalesWorkflowTests : IAsyncLifetime
{
    private readonly SalesApi api = new(Environment.GetEnvironmentVariable(IsolatedSqlServer.Variable));
    private SalesBrowser coordinator = null!, buyerA = null!, buyerB = null!;

    public async Task InitializeAsync()
    {
        await api.Initialize();
        coordinator = await api.Browser("coordinator");
        buyerA = await api.Browser("buyer-a");
        buyerB = await api.Browser("buyer-b");
    }

    public async Task DisposeAsync()
    {
        coordinator?.Dispose();
        buyerA?.Dispose();
        buyerB?.Dispose();
        await api.DisposeAsync();
    }

    [Fact]
    public async Task Appendix_A_prices_buyer_specific_quotes_and_commits_the_two_orders_once()
    {
        var draft = await CreateDraft(coordinator);
        var quoted = await Issue(coordinator, draft);
        var a = await buyerA.Send(HttpMethod.Get, "quote-versions/" + quoted.A, HttpStatusCode.OK);
        var b = await buyerB.Send(HttpMethod.Get, "quote-versions/" + quoted.B, HttpStatusCode.OK);
        Assert.Equal("2500.00", a.Text("freightShareBdt"));
        Assert.Equal("1500.00", b.Text("freightShareBdt"));
        Assert.Equal("5250.00", a.Text("dueNowBdt"));
        Assert.Equal("3000.00", b.Text("dueNowBdt"));
        Assert.Equal("0.00", a.Text("storageFeeBdt"));
        Assert.Equal("300.00", b.Text("storageFeeBdt"));
        Assert.Equal("47250.00", a.Text("expectedDeliveryBalanceBdt"));
        Assert.Equal("28800.00", b.Text("expectedDeliveryBalanceBdt"));
        Assert.Equal(3, a.Body.GetProperty("lines").GetArrayLength());
        Assert.Equal(2, b.Body.GetProperty("lines").GetArrayLength());

        await buyerA.Send(HttpMethod.Get, "quote-versions/" + quoted.B, HttpStatusCode.Forbidden);
        using var anonymous = await api.Browser();
        using var operatorBrowser = await api.Browser("transport");
        foreach (var path in new[] { $"quote-versions/{quoted.A}/accept", $"requests/101/quote-versions/{quoted.A}/accept" })
        {
            await anonymous.Send(HttpMethod.Post, path, HttpStatusCode.Unauthorized);
            await buyerB.Send(HttpMethod.Post, path, HttpStatusCode.Forbidden);
            await operatorBrowser.Send(HttpMethod.Post, path, HttpStatusCode.Forbidden);
        }
        await buyerA.Send(HttpMethod.Post, $"requests/102/quote-versions/{quoted.A}/accept", HttpStatusCode.NotFound);
        await Accept(quoted, buyerA, buyerB);
        await buyerA.Send(HttpMethod.Post, $"quote-versions/{quoted.A}/accept", HttpStatusCode.OK);
        var key = Guid.NewGuid();
        var committed = await Confirm(coordinator, quoted, key, HttpStatusCode.Created);
        var replay = await Confirm(coordinator, quoted, key, HttpStatusCode.OK);
        var orders = committed.Body.GetProperty("orders");
        Assert.Equal(2, orders.GetArrayLength());
        Assert.Equal(orders.GetRawText(), replay.Body.GetProperty("orders").GetRawText());
        await buyerA.Send(HttpMethod.Post, $"plans/{quoted.Plan}/confirm", HttpStatusCode.Forbidden, new { round = 1 }, quoted.Tag, key);
        using var other = await api.Browser("other-coordinator");
        await Confirm(other, quoted, key, HttpStatusCode.Forbidden);
        var changed = await coordinator.Send(HttpMethod.Post, $"plans/{quoted.Plan}/confirm",
            HttpStatusCode.Conflict, new { round = 2 }, quoted.Tag, key);
        Assert.Equal("idempotency_conflict", changed.Text("code"));

        var orderA = OrderId(orders, "101");
        var orderB = OrderId(orders, "102");
        var visible = await buyerA.Send(HttpMethod.Get, "orders", HttpStatusCode.OK);
        Assert.Single(visible.Body.GetProperty("items").EnumerateArray());
        var detail = await buyerA.Send(HttpMethod.Get, "orders/" + orderA, HttpStatusCode.OK);
        Assert.Equal(3, detail.Body.GetProperty("lines").GetArrayLength());
        await buyerA.Send(HttpMethod.Get, "orders/" + orderB, HttpStatusCode.Forbidden);
        await buyerA.Send(HttpMethod.Get, $"orders/{orderB}/milestones", HttpStatusCode.Forbidden);
        await buyerA.Send(HttpMethod.Get, $"orders/{orderA}/milestones", HttpStatusCode.OK);
        await api.Inspect(async db =>
        {
            Assert.Equal(2, await db.Set<SalesOrder>().CountAsync());
            Assert.Equal(5, await db.Set<OrderLine>().CountAsync());
            var allocations = await db.LotAllocations.ToListAsync();
            Assert.Equal(5, allocations.Count);
            Assert.All(allocations, row => Assert.Equal("Reserved", row.State));
            Assert.Equal(800_000, allocations.Sum(row => row.AllocatedG));
            Assert.Equal(5, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM FixtureBookings").SingleAsync());
            Assert.Equal(1, await db.Set<CommandResult>().CountAsync(x => x.SubmissionKey == key));
            Assert.Equal(0, (await db.Lots.SingleAsync(l => l.Id == 11)).AvailableG);
            Assert.Equal(50_000, (await db.Lots.SingleAsync(l => l.Id == 12)).AvailableG);
            Assert.Equal(50_000, (await db.Lots.SingleAsync(l => l.Id == 13)).AvailableG);
            var trip = (await FixtureModules.ResourceAsync(db, 21))!;
            Assert.Equal((120_000L, 10, 0m), (trip.Grams, trip.Crates, trip.Fare));
            Assert.Equal("Fulfilled", (await db.Requests.SingleAsync(r => r.Id == 101)).Status);
            Assert.Equal(0, (await FixtureModules.ResourceAsync(db, 71))!.Grams);
            return true;
        });
    }

    [Fact]
    public async Task Editing_a_quoted_plan_requires_its_ETag_and_new_buyer_consent()
    {
        var draft = await CreateDraft(coordinator);
        var first = await Issue(coordinator, draft);
        await Accept(first, buyerA, buyerB);
        await coordinator.Send(HttpMethod.Patch, "plans/" + first.Plan, HttpStatusCode.PreconditionRequired, AppendixA.Draft);
        await coordinator.Send(HttpMethod.Patch, "plans/" + first.Plan, HttpStatusCode.PreconditionFailed, AppendixA.Draft, draft.Tag);
        var updated = await coordinator.Send(HttpMethod.Patch, "plans/" + first.Plan, HttpStatusCode.OK, AppendixA.Draft, first.Tag);
        var second = await Issue(coordinator, new(first.Plan, updated.RequiredTag));
        Assert.NotEqual(first.A, second.A);
        Assert.Equal(2, second.RoundNumber);
        await buyerA.Send(HttpMethod.Post, $"quote-versions/{first.A}/accept", HttpStatusCode.Conflict);
        await Confirm(coordinator, second, Guid.NewGuid(), HttpStatusCode.Conflict);
        await Accept(second, buyerA, buyerB);
        await Confirm(coordinator, second, Guid.NewGuid(), HttpStatusCode.Created);
    }

    [Theory]
    [InlineData("stock_unavailable", 11, 399_999, 0)]
    [InlineData("trip_capacity", 21, 879_999, 50)]
    [InlineData("trip_capacity", 21, 1_000_000, 39)]
    [InlineData("storage_capacity", 71, 329_999, 15)]
    [InlineData("adapter", 71, 330_000, 15)]
    public async Task Any_shortage_rolls_back_orders_reservations_and_the_command_key(
        string failure, int resource, long grams, int crates)
    {
        var quoted = await Issue(coordinator, await CreateDraft(coordinator));
        await Accept(quoted, buyerA, buyerB);
        var original = await api.Inspect(async db => resource == 11
            ? new FixtureModules.Resource { Grams = (await db.Lots.SingleAsync(l => l.Id == resource)).AvailableG, State = "Published" }
            : (await FixtureModules.ResourceAsync(db, resource))!);
        // "Unavailable" is discovered inside the adapter after the earlier order's writes.
        var state = failure == "adapter" ? "Unavailable" : original.State;
        await UpdateResource(resource, grams, crates, state);
        var key = Guid.NewGuid();
        var rejected = await Confirm(coordinator, quoted, key, HttpStatusCode.Conflict);
        Assert.Equal(failure == "adapter" ? "storage_capacity" : failure, rejected.Text("code"));
        await api.Inspect(async db =>
        {
            Assert.Empty(await db.Set<SalesOrder>().ToListAsync());
            Assert.Empty(await db.Set<OrderLine>().ToListAsync());
            Assert.Empty(await db.LotAllocations.ToListAsync());
            Assert.False(await db.Set<CommandResult>().AnyAsync(x => x.SubmissionKey == key));
            Assert.Equal("Quoted", (await db.Set<SalesPlan>().SingleAsync()).State);
            Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM FixtureBookings").SingleAsync());
            Assert.Equal(resource == 11 ? grams : 400_000, (await db.Lots.SingleAsync(l => l.Id == 11)).AvailableG);
            Assert.Equal("Open", (await db.Requests.SingleAsync(r => r.Id == 101)).Status);
            Assert.Equal("Open", (await db.Requests.SingleAsync(r => r.Id == 102)).Status);
            return true;
        });
        await UpdateResource(resource, original.Grams, original.Crates, original.State);
        await Confirm(coordinator, quoted, key, HttpStatusCode.Created);
    }

    [Fact]
    public async Task Different_plans_competing_for_one_lot_have_one_success_and_one_stock_conflict()
    {
        await api.Inspect(db => db.Requests.ExecuteUpdateAsync(update => update
            .SetProperty(r => r.RequestedG, 300_000L)
            .SetProperty(r => r.StorageFrom, (DateOnly?)null)
            .SetProperty(r => r.StorageUntil, (DateOnly?)null)));
        await api.Inspect(db => db.Database.ExecuteSqlRawAsync("UPDATE FixtureResources SET Fare=8000 WHERE Id=21"));
        using var secondSession = await api.Browser("coordinator");

        async Task<(Round Round, Guid Key)> Prepare(string requestId, SalesBrowser browser, SalesBrowser buyer)
        {
            await browser.Send(HttpMethod.Post, $"requests/{requestId}/claim", HttpStatusCode.OK,
                etag: await browser.RequestTag(requestId));
            var draft = await browser.Send(HttpMethod.Post, "plans", HttpStatusCode.Created,
                new { tripId = "21", requestIds = new[] { requestId } });
            var plan = draft.Text("planId");
            var fare = (51 + long.Parse(plan, System.Globalization.CultureInfo.InvariantCulture))
                .ToString(System.Globalization.CultureInfo.InvariantCulture);
            var body = new { fareOfferId = fare, requests = new[] { new { requestId, lines = new[]
            {
                new { lotId = "11", netG = "300000", grossG = "330000", crates = 15, storageDays = Array.Empty<object>() }
            } } } };
            var reply = await browser.Send(HttpMethod.Post, $"plans/{plan}/quote-rounds", HttpStatusCode.Created,
                body, draft.RequiredTag);
            var version = reply.Body.GetProperty("quotes")[0].GetProperty("quoteVersionId").GetString()!;
            await buyer.Send(HttpMethod.Post, $"quote-versions/{version}/accept", HttpStatusCode.Created);
            return (new Round(plan, reply.RequiredTag, 1, version, version), Guid.NewGuid());
        }
        var first = await Prepare("101", coordinator, buyerA);
        var second = await Prepare("102", secondSession, buyerB);
        var sqlServer = await api.Inspect(db => Task.FromResult(db.Database.IsSqlServer()));
        async Task<SalesReply> Send(SalesBrowser browser, (Round Round, Guid Key) command) =>
            await Confirm(browser, command.Round, command.Key, HttpStatusCode.Created, HttpStatusCode.Conflict);
        // SQLite uses one in-memory connection. The SQL Server variant uses concurrent independent sessions.
        var replies = sqlServer
            ? await Task.WhenAll(Send(coordinator, first), Send(secondSession, second))
            : new[] { await Send(coordinator, first), await Send(secondSession, second) };
        var winner = Assert.Single(replies, item => item.Status == HttpStatusCode.Created);
        var rejected = Assert.Single(replies, item => item.Status == HttpStatusCode.Conflict);
        Assert.Equal("stock_unavailable", rejected.Text("code"));
        var winnerRequest = winner.Body.GetProperty("orders")[0].GetProperty("requestId").GetString();
        await api.Inspect(async db =>
        {
            Assert.Equal(1, await db.Set<SalesOrder>().CountAsync());
            Assert.Equal(1, await db.Set<OrderLine>().CountAsync());
            Assert.Equal(1, await db.Set<CommandResult>().CountAsync(x => x.SubmissionKey == first.Key || x.SubmissionKey == second.Key));
            Assert.Equal(1, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM FixtureBookings").SingleAsync());
            Assert.Equal(100_000, (await db.Lots.SingleAsync(l => l.Id == 11)).AvailableG);
            var trip = (await FixtureModules.ResourceAsync(db, 21))!;
            Assert.Equal((670_000L, 35, 4_000m), (trip.Grams, trip.Crates, trip.Fare));
            Assert.Equal(winnerRequest == "101" ? "Fulfilled" : "Open", (await db.Requests.SingleAsync(r => r.Id == 101)).Status);
            Assert.Equal(winnerRequest == "102" ? "Fulfilled" : "Open", (await db.Requests.SingleAsync(r => r.Id == 102)).Status);
            return true;
        });
    }

    [Fact]
    public async Task Second_storage_day_rolls_back_the_first_day_and_both_orders()
    {
        await api.Inspect(db => db.Requests.Where(r => r.Id == 102).ExecuteUpdateAsync(update =>
            update.SetProperty(r => r.StorageFrom, new DateOnly(2030, 11, 29))));
        var quoted = await Issue(coordinator, await CreateDraft(coordinator), twoNights: true);
        await Accept(quoted, buyerA, buyerB);
        var key = Guid.NewGuid();
        foreach (var (grams, state) in new[] { (329_999L, "Open"), (330_000L, "Unavailable") })
        {
            await UpdateResource(71, grams, 15, state);
            var failure = await Confirm(coordinator, quoted, key, HttpStatusCode.Conflict);
            Assert.Equal("storage_capacity", failure.Text("code"));
            await api.Inspect(async db =>
            {
                Assert.False(await db.Set<SalesOrder>().AnyAsync());
                Assert.False(await db.Set<CommandResult>().AnyAsync(x => x.SubmissionKey == key));
                Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM FixtureStorageBookings").SingleAsync());
                Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM FixtureBookings").SingleAsync());
                Assert.Equal(330_000, (await FixtureModules.ResourceAsync(db, 70))!.Grams);
                Assert.Equal(400_000, (await db.Lots.SingleAsync(l => l.Id == 11)).AvailableG);
                Assert.Equal(1_000_000, (await FixtureModules.ResourceAsync(db, 21))!.Grams);
                return true;
            });
        }
        await UpdateResource(71, 330_000, 15, "Open");
        await Confirm(coordinator, quoted, key, HttpStatusCode.Created);
        Assert.Equal(4, await api.Inspect(db =>
            db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM FixtureStorageBookings").SingleAsync()));
        Assert.Equal(0, (await api.Inspect(db => FixtureModules.ResourceAsync(db, 70)))!.Grams);
        Assert.Equal(0, (await api.Inspect(db => FixtureModules.ResourceAsync(db, 71)))!.Grams);
    }

    [Fact]
    public async Task Cancellation_keeps_collected_stock_until_the_operator_returns_it()
    {
        var quoted = await Issue(coordinator, await CreateDraft(coordinator));
        await Accept(quoted, buyerA, buyerB);
        var confirmed = await Confirm(coordinator, quoted, Guid.NewGuid(), HttpStatusCode.Created);
        var planId = long.Parse(quoted.Plan, System.Globalization.CultureInfo.InvariantCulture);
        var id = await api.Inspect(db => db.Set<SalesOrder>().Where(o => o.RequestId == AppendixA.FirstRequest)
            .SelectMany(o => o.Lines).Where(l => l.QuoteLine.LotId == 11).Select(l => l.Id).SingleAsync());

        // Only physical evidence comes from the fixture. Exercise the actual custody and
        // cancellation handoff under one transaction, including finalization on return.
        async Task RecordMovement(bool returned)
        {
            await using var services = api.Services.CreateAsyncScope();
            var scope = services.ServiceProvider.GetRequiredService<SalesScope>();
            var custody = scope.Port<IMarketplaceCustody>();
            var db = scope.Db;
            var actor = await db.Users.Where(u => u.Email == "transport@example.test")
                .Select(u => new CurrentActor(u.Id, u.CooperativeId, u.DisplayName, ParticipantRoles.TransportOperator))
                .SingleAsync();
            await using var transaction = await db.Database.BeginTransactionAsync();
            await custody.LockSourcesAsync(scope, planId, [id], default);
            if (returned)
            {
                Assert.Equal(1, await db.Database.ExecuteSqlAsync(
                    $"UPDATE FixtureBookings SET State='Returned' WHERE LineId={id} AND State='Collected'"));
                await db.Database.ExecuteSqlRawAsync(
                    "UPDATE FixtureResources SET Grams=Grams+220000,Crates=Crates+10,Fare=Fare+1000 WHERE Id=21");
                Assert.Equal(200_000, await custody.ReturnToFarmerAsync(scope, planId, [id], default));
            }
            else
            {
                Assert.Equal(1, await db.Database.ExecuteSqlAsync(
                    $"UPDATE FixtureBookings SET State='Collected' WHERE LineId={id} AND State='Reserved'"));
                await custody.MarkCollectedAsync(scope, planId, [id], default);
            }
            await OrderLifecycle.UpdateFromEvidenceAsync(scope, planId, actor, default);
            await transaction.CommitAsync();
        }

        await RecordMovement(returned: false);
        var path = $"plans/{quoted.Plan}/cancel";
        var reason = new { reason = "Buyer withdrew before dispatch" };
        var key = Guid.NewGuid();
        var pending = await coordinator.Send(HttpMethod.Post, path, HttpStatusCode.OK, reason, confirmed.RequiredTag, key);
        Assert.Equal("CancelPending", pending.Text("state"));
        await coordinator.Send(HttpMethod.Post, path, HttpStatusCode.OK, reason, confirmed.RequiredTag, key);
        await api.Inspect(async db =>
        {
            Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM FixtureCancellations").SingleAsync());
            Assert.Equal(200_000, (await db.Lots.SingleAsync(l => l.Id == 11)).AvailableG);
            Assert.Equal("Collected", (await db.LotAllocations.SingleAsync(a => a.OrderLineId == id)).State);
            Assert.Equal(4, await db.LotAllocations.CountAsync(a => a.State == "Released"));
            return true;
        });
        await RecordMovement(returned: true);
        var finished = await coordinator.Send(HttpMethod.Get, $"plans/{quoted.Plan}", HttpStatusCode.OK);
        Assert.Equal("Cancelled", finished.Text("state"));
        Assert.Equal(400_000, await api.Inspect(db => db.Lots.Where(l => l.Id == 11).Select(l => l.AvailableG).SingleAsync()));
        Assert.Equal(1, await api.Inspect(db => db.LotAllocations.CountAsync(a => a.State == "Returned")));
        Assert.Equal(2, await api.Inspect(db => db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM FixtureCancellations").SingleAsync()));
    }

    [Fact]
    public async Task Dispatched_order_requires_an_evidenced_resolution_and_preserves_allocations()
    {
        var quoted = await Issue(coordinator, await CreateDraft(coordinator));
        await Accept(quoted, buyerA, buyerB);
        var confirmed = await Confirm(coordinator, quoted, Guid.NewGuid(), HttpStatusCode.Created);
        var id = await api.Inspect(async db =>
        {
            var first = await db.Set<OrderLine>().MinAsync(x => x.Id);
            await db.Database.ExecuteSqlAsync($"UPDATE FixtureBookings SET State='Dispatched' WHERE LineId={first}");
            return first.ToString(System.Globalization.CultureInfo.InvariantCulture);
        });
        await coordinator.Send(HttpMethod.Post, $"plans/{quoted.Plan}/cancel", HttpStatusCode.Conflict,
            new { reason = "Late cancellation" }, confirmed.RequiredTag);
        var resolution = new { reason = "Buyer reported a delayed truck", action = "Await buyer receipt",
            evidence = new { orderLineId = id, kind = "Dispatched" } };
        await coordinator.Send(HttpMethod.Post, $"plans/{quoted.Plan}/resolutions", HttpStatusCode.Created, resolution, confirmed.RequiredTag);
        Assert.Equal("Confirmed", await api.Inspect(db => db.Set<SalesPlan>().Select(x => x.State).SingleAsync()));
        Assert.Equal(0, await api.Inspect(db => db.Lots.Where(l => l.Id == 11).Select(l => l.AvailableG).SingleAsync()));
    }

    [Fact]
    public async Task Settlement_reads_frozen_scoped_facts_and_completes_only_after_every_line_is_received()
    {
        var quoted = await Issue(coordinator, await CreateDraft(coordinator));
        await Accept(quoted, buyerA, buyerB);
        await Confirm(coordinator, quoted, Guid.NewGuid(), HttpStatusCode.Created);
        await using var services = api.Services.CreateAsyncScope();
        var scope = services.ServiceProvider.GetRequiredService<SalesScope>();
        var db = scope.Db;
        await using var transaction = await db.Database.BeginTransactionAsync();
        var plan = await db.Set<SalesPlan>().SingleAsync();
        var orders = await db.Set<SalesOrder>().OrderBy(o => o.RequestId).ToListAsync();
        var actor = new CurrentActor(orders[0].BuyerId, plan.CooperativeId, "buyer-a", ParticipantRoles.Buyer);
        var own = await SettlementOrderFacts.LoadAsync(scope, actor, plan.Id, orders[0].Id, default);
        Assert.Equal(5_250m, own.Lines.Sum(l => l.RequiredAdvanceBdt));
        Assert.Equal(2_500m, own.Lines.Sum(l => l.FreightShareBdt));
        var denied = await Assert.ThrowsAsync<SalesError>(
            () => SettlementOrderFacts.LoadAsync(scope, actor, plan.Id, orders[1].Id, default));
        Assert.Equal(403, denied.Status);

        await db.Database.ExecuteSqlAsync($"UPDATE FixtureBookings SET State='Received' WHERE OrderId={orders[0].Id}");
        await OrderLifecycle.UpdateFromEvidenceAsync(scope, plan.Id, actor, default);
        Assert.Equal("Confirmed", plan.State);
        await db.Database.ExecuteSqlAsync($"UPDATE FixtureBookings SET State='Received' WHERE OrderId={orders[1].Id}");
        var lastBuyer = new CurrentActor(orders[1].BuyerId, plan.CooperativeId, "buyer-b", ParticipantRoles.Buyer);
        await OrderLifecycle.UpdateFromEvidenceAsync(scope, plan.Id, lastBuyer, default);
        Assert.Equal("Completed", plan.State);
        await OrderLifecycle.UpdateFromEvidenceAsync(scope, plan.Id, lastBuyer, default);
        Assert.Equal(1, await db.Set<PlanEvent>().CountAsync(x => x.PlanId == plan.Id && x.Kind == "Completed"));
        await transaction.CommitAsync();
    }

    private Task<int> UpdateResource(int id, long grams, int crates, string state) =>
        api.Inspect(db => id == 11
            ? db.Lots.Where(l => l.Id == id).ExecuteUpdateAsync(update => update.SetProperty(l => l.AvailableG, grams))
            : db.Database.ExecuteSqlAsync($"UPDATE FixtureResources SET Grams={grams}, Crates={crates}, State={state} WHERE Id={id}"));

    internal sealed record Draft(string Plan, string Tag);
    internal sealed record Round(string Plan, string Tag, int RoundNumber, string A, string B);

    internal static async Task<Draft> CreateDraft(SalesBrowser coordinator)
    {
        foreach (var id in new[] { "101", "102" })
            await coordinator.Send(HttpMethod.Post, $"requests/{id}/claim", HttpStatusCode.OK,
                etag: await coordinator.RequestTag(id));
        var result = await coordinator.Send(HttpMethod.Post, "plans", HttpStatusCode.Created, AppendixA.Draft);
        return new(result.Text("planId"), result.RequiredTag);
    }

    internal static async Task<Round> Issue(SalesBrowser coordinator, Draft draft, bool twoNights = false)
    {
        var result = await coordinator.Send(HttpMethod.Post, $"plans/{draft.Plan}/quote-rounds", HttpStatusCode.Created, AppendixA.QuoteForStay(twoNights), draft.Tag);
        var versions = result.Body.GetProperty("quotes").EnumerateArray().ToDictionary(
            item => item.GetProperty("requestId").GetString()!, item => item.GetProperty("quoteVersionId").GetString()!);
        return new(draft.Plan, result.RequiredTag, result.Body.GetProperty("round").GetInt32(), versions["101"], versions["102"]);
    }

    internal static async Task Accept(Round round, SalesBrowser a, SalesBrowser b)
    {
        await a.Send(HttpMethod.Post, $"quote-versions/{round.A}/accept", HttpStatusCode.Created);
        await b.Send(HttpMethod.Post, $"requests/102/quote-versions/{round.B}/accept", HttpStatusCode.Created);
    }

    internal static Task<SalesReply> Confirm(SalesBrowser coordinator, Round round, Guid key,
        HttpStatusCode expected, HttpStatusCode? alternative = null) =>
        coordinator.Send(HttpMethod.Post, $"plans/{round.Plan}/confirm", expected, new { round = round.RoundNumber }, round.Tag, key, alternative);

    private static string OrderId(JsonElement orders, string requestId) => orders.EnumerateArray()
        .Single(o => o.GetProperty("requestId").GetString() == requestId).GetProperty("orderId").GetString()!;
}
