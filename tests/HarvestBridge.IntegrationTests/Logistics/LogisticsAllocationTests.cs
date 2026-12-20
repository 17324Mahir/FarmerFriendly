using HarvestBridge.BLL.Services.Logistics;
using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Logistics;

public sealed class LogisticsAllocationTests
{
    [Fact]
    public async Task Confirmation_records_exact_source_and_per_day_capacity()
    {
        await using var fixture = await LogisticsAllocationFixture.CreateAsync(nights: 2);
        await fixture.ConfirmAsync();
        var trip = await fixture.Db.Trips.SingleAsync();
        Assert.Equal(252000L, trip.UsedGrossG);
        Assert.Equal(20, trip.UsedCrates);
        Assert.Equal(200m, trip.CommittedFareBdt);
        Assert.Equal(2, await fixture.Db.TripReservations.CountAsync());
        Assert.Equal(4, await fixture.Db.StorageReservations.CountAsync());
        Assert.All(await fixture.Db.BayDays.ToArrayAsync(), day =>
        {
            Assert.Equal(252000L, day.UsedGrossG);
            Assert.Equal(20, day.UsedCrates);
        });
        Assert.Equal(150000L, await fixture.Db.Lots.Select(l => l.AvailableG).SingleAsync());
        Assert.All(await fixture.Db.Requests.ToArrayAsync(), request => Assert.Equal("Fulfilled", request.Status));
    }

    [Theory]
    [InlineData("grams")]
    [InlineData("crates")]
    [InlineData("fare")]
    [InlineData("second-day")]
    public async Task Any_resource_failure_rolls_back_orders_stock_and_all_earlier_capacity(string resource)
    {
        await using var fixture = await LogisticsAllocationFixture.CreateAsync(nights: 2, createOrders: false);
        var trip = await fixture.Db.Trips.SingleAsync();
        if (resource == "grams") trip.MaxGrossG = 200000;
        if (resource == "crates") trip.MaxCrates = 19;
        if (resource == "fare") trip.FareBudgetBdt = 199m;
        if (resource == "second-day")
            (await fixture.Db.BayDays.OrderBy(d => d.LocalDate).LastAsync()).MaxCrates = 19;
        await fixture.Db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<CommandException>(() => fixture.ConfirmAsync());
        Assert.Equal(409, error.Status);
        Assert.Equal(0, await fixture.Db.Set<SalesOrder>().CountAsync());
        Assert.Equal(0, await fixture.Db.LotAllocations.CountAsync());
        Assert.Equal(0, await fixture.Db.TripReservations.CountAsync());
        Assert.Equal(0, await fixture.Db.StorageReservations.CountAsync());
        Assert.Equal(400000L, await fixture.Db.Lots.Select(l => l.AvailableG).SingleAsync());
        Assert.All(await fixture.Db.BayDays.ToArrayAsync(), day => Assert.Equal(0L, day.UsedGrossG));
        var stored = await fixture.Db.Trips.AsNoTracking().SingleAsync();
        Assert.Equal(0L, stored.UsedGrossG);
        Assert.Equal(0, stored.UsedCrates);
        Assert.Equal(0m, stored.CommittedFareBdt);
    }

    [Fact]
    public async Task Superseded_fare_cannot_reserve_capacity()
    {
        await using var fixture = await LogisticsAllocationFixture.CreateAsync();
        var old = await fixture.Db.FareOffers.SingleAsync();
        fixture.Db.FareOffers.Add(new FareOffer
        {
            TripId = old.TripId,
            PlanId = old.PlanId,
            Revision = 2,
            AmountBdt = old.AmountBdt,
            ApprovedBy = old.ApprovedBy,
            ApprovedAtUtc = old.ApprovedAtUtc.AddMinutes(1)
        });
        await fixture.Db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<CommandException>(() => fixture.ConfirmAsync());
        Assert.Equal("fare_superseded", error.Code);
        Assert.Equal(0, await fixture.Db.TripReservations.CountAsync());
        Assert.Equal(400000L, await fixture.Db.Lots.Select(l => l.AvailableG).SingleAsync());
    }

    [Fact]
    public async Task Forged_gross_load_is_rejected_against_the_persisted_quote()
    {
        await using var fixture = await LogisticsAllocationFixture.CreateAsync();
        var original = fixture.Market.Bookings[0];
        fixture.Market.Bookings[0] = original with
        {
            Lines = [original.Lines[0] with { GrossG = 1 }]
        };
        var error = await Assert.ThrowsAsync<CommandException>(() => fixture.ConfirmAsync());
        Assert.Contains(error.Code, new[] { "invalid_booking", "allocation_conflict" });
        Assert.Equal(0, await fixture.Db.TripReservations.CountAsync());
        Assert.Equal(400000L, await fixture.Db.Lots.Select(l => l.AvailableG).SingleAsync());
    }

    [Fact]
    public async Task Unused_capacity_and_stock_release_once_and_keep_reservation_history()
    {
        await using var fixture = await LogisticsAllocationFixture.CreateAsync(nights: 1);
        await fixture.ConfirmAsync();
        var lines = fixture.Market.Bookings.SelectMany(b => b.Lines).Select(l => l.OrderLineId).ToArray();
        await fixture.Market.RunAsync(async unit =>
        {
            await unit.Scope.LockPlan(fixture.Market.FirstPlanId, CancellationToken.None);
            await unit.Market.LockStockForReleaseAsync(unit.Scope, lines, CancellationToken.None);
            var release = await fixture.Allocation.ReleaseUnusedTransportAsync(
                unit.Scope, fixture.Market.FirstPlanId, lines, CancellationToken.None);
            Assert.Equal(lines.Order(), release.NewlyReleasedLineIds.Order());
            Assert.Empty(release.OutstandingLineIds);
            await unit.Market.ReleaseUnusedStockAsync(unit.Scope, release.NewlyReleasedLineIds, CancellationToken.None);
        });
        await fixture.Market.RunAsync(async unit =>
        {
            await unit.Scope.LockPlan(fixture.Market.FirstPlanId, CancellationToken.None);
            await unit.Market.LockStockForReleaseAsync(unit.Scope, lines, CancellationToken.None);
            var replay = await fixture.Allocation.ReleaseUnusedTransportAsync(
                unit.Scope, fixture.Market.FirstPlanId, lines, CancellationToken.None);
            Assert.Empty(replay.NewlyReleasedLineIds);
            Assert.Equal(lines.Order(), replay.PreviouslyClosedLineIds.Order());
        });
        Assert.Equal(400000L, await fixture.Db.Lots.Select(l => l.AvailableG).SingleAsync());
        Assert.All(await fixture.Db.TripReservations.ToArrayAsync(), row => Assert.Equal("Released", row.State));
        Assert.All(await fixture.Db.StorageReservations.ToArrayAsync(), row => Assert.Equal("Released", row.State));
        Assert.Equal(0L, await fixture.Db.Trips.Select(t => t.UsedGrossG).SingleAsync());
        Assert.Equal(0m, await fixture.Db.Trips.Select(t => t.CommittedFareBdt).SingleAsync());
    }

    [Fact]
    public async Task Cancellation_retains_collected_trip_and_occupied_storage_until_physical_handoff()
    {
        await using var fixture = await LogisticsAllocationFixture.CreateAsync(nights: 1);
        await fixture.ConfirmAsync();
        var first = fixture.Market.Bookings[0].Lines[0].OrderLineId;
        var row = await fixture.Db.TripReservations.SingleAsync(r => r.OrderLineId == first);
        row.State = "Collected";
        foreach (var day in await fixture.Db.StorageReservations.Where(r => r.OrderLineId == first).ToListAsync())
            day.State = "Occupied";
        await fixture.Db.SaveChangesAsync();
        var lines = fixture.Market.Bookings.SelectMany(b => b.Lines).Select(l => l.OrderLineId).ToArray();
        await fixture.Market.RunAsync(async unit =>
        {
            await unit.Scope.LockPlan(fixture.Market.FirstPlanId, CancellationToken.None);
            await unit.Market.LockStockForReleaseAsync(unit.Scope, lines, CancellationToken.None);
            var release = await fixture.Allocation.ReleaseUnusedTransportAsync(
                unit.Scope, fixture.Market.FirstPlanId, lines, CancellationToken.None);
            Assert.Equal(new[] { first }, release.OutstandingLineIds);
            Assert.Single(release.NewlyReleasedLineIds);
        });
        Assert.Equal(151000L, await fixture.Db.Trips.Select(t => t.UsedGrossG).SingleAsync());
        Assert.Equal(151000L, await fixture.Db.BayDays.Select(d => d.UsedGrossG).SingleAsync());
        Assert.Equal("Occupied", await fixture.Db.StorageReservations.Where(r => r.OrderLineId == first)
            .Select(r => r.State).SingleAsync());
    }

    [Fact]
    public async Task Shipment_evidence_is_order_scoped_and_survives_exceptional_trip_closure()
    {
        await using var fixture = await LogisticsAllocationFixture.CreateAsync();
        await fixture.ConfirmAsync();
        var actor = await fixture.Db.Set<SalesPlan>().Select(p => p.CoordinatorId).SingleAsync();
        foreach (var booking in fixture.Market.Bookings)
        {
            var line = booking.Lines.Single();
            fixture.Db.HandlingEvents.Add(new HandlingEvent
            {
                OrderLineId = line.OrderLineId,
                Kind = "Dispatched",
                ActorId = actor,
                AtUtc = DateTime.UtcNow,
                DispatchedNetG = line.NetG
            });
        }
        (await fixture.Db.Trips.SingleAsync()).Status = "Cancelled";
        await fixture.Db.SaveChangesAsync();
        var adapter = new LogisticsShipmentEvidence(new LogisticsRepository(fixture.Db));
        foreach (var booking in fixture.Market.Bookings)
        {
            var facts = await adapter.GetDispatchFactsAsync(fixture.Market.Unit.Scope, booking.OrderId, CancellationToken.None);
            var fact = Assert.Single(facts);
            Assert.Equal(booking.Lines[0].OrderLineId, fact.OrderLineId);
            Assert.Equal(booking.Lines[0].NetG, fact.DispatchedG);
        }
    }
}