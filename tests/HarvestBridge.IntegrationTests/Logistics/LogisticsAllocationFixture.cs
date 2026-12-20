using HarvestBridge.BLL.Services.Logistics;
using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using HarvestBridge.IntegrationTests.Marketplace;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Logistics;

// Adds durable Logistics records to the existing accepted Marketplace shipment fixture.
internal sealed class LogisticsAllocationFixture : IAsyncDisposable
{
    private LogisticsAllocationFixture(MarketplaceAllocationFixture market) => Market = market;

    internal MarketplaceAllocationFixture Market { get; }
    internal HarvestBridgeDbContext Db => Market.Db;
    internal long TripId { get; private set; }
    internal long[] DayIds { get; private set; } = [];
    internal Dictionary<long, long> Offers { get; } = [];
    internal LogisticsOrderAllocation Allocation => new(new LogisticsRepository(Db));

    internal static async Task<LogisticsAllocationFixture> CreateAsync(
        int nights = 0, bool createOrders = true, string? sqlConnection = null)
    {
        var source = sqlConnection is null
            ? await MarketplaceAllocationFixture.CreateAsync(createOrders: createOrders)
            : await MarketplaceAllocationFixture.CreateSqlServerAsync(sqlConnection);

        var fixture = new LogisticsAllocationFixture(source);

        try
        {
            await fixture.InitializeAsync(nights);
            return fixture;
        }
        catch
        {
            await fixture.DisposeAsync();
            throw;
        }
    }

    private async Task InitializeAsync(int nights)
    {
        var plans = await Db.Set<SalesPlan>().OrderBy(p => p.Id).ToArrayAsync();

        var vehicle = new Vehicle
        {
            ProviderId = 1,
            Registration = "LOGISTICS-FIXTURE",
            RatedGrossG = 2_000_000,
            RatedCrates = 100
        };

        Db.Vehicles.Add(vehicle);
        await Db.SaveChangesAsync();

        var trip = new Trip
        {
            VehicleId = vehicle.Id,
            CoordinatorId = plans[0].CoordinatorId,
            Destination = "Fixture destination",
            PickupFromUtc = MarketplaceAllocationFixture.At(8),
            PickupToUtc = MarketplaceAllocationFixture.At(12),
            DeliverFromUtc = MarketplaceAllocationFixture.At(14),
            DeliverToUtc = MarketplaceAllocationFixture.At(18),
            MaxGrossG = 1_000_000,
            MaxCrates = 50,
            FareBudgetBdt = 1_000
        };

        Db.Trips.Add(trip);
        await Db.SaveChangesAsync();
        TripId = trip.Id;

        foreach (var plan in plans)
        {
            plan.TripId = trip.Id;

            var quotes = await Db.Set<QuoteVersion>()
                .Where(q => q.PlanRequest.PlanId == plan.Id)
                .Include(q => q.Lines)
                .ToListAsync();

            var fare = new FareOffer
            {
                TripId = trip.Id,
                PlanId = plan.Id,
                Revision = 1,
                AmountBdt = quotes.SelectMany(q => q.Lines).Sum(l => l.FreightShareBdt),
                ApprovedBy = plan.CoordinatorId,
                ApprovedAtUtc = MarketplaceAllocationFixture.At(1)
            };

            Db.FareOffers.Add(fare);
            await Db.SaveChangesAsync();
            Offers.Add(plan.Id, fare.Id);

            foreach (var quote in quotes)
            {
                quote.TripId = trip.Id;
                quote.FareOfferId = fare.Id;
            }
        }

        if (nights > 0)
        {
            var profile = new StorageProfile
            {
                ProviderId = 3,
                CropId = 1,
                ProfileCode = "TOMATO-CRATES",
                Revision = 1,
                FactoryKind = "VentilatedCrates"
            };

            var bay = new StorageBay
            {
                ProviderId = 3,
                Code = "TEST-BAY",
                Location = "Fixture depot"
            };

            Db.StorageProfiles.Add(profile);
            Db.StorageBays.Add(bay);
            await Db.SaveChangesAsync();

            var from = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));

            var days = Enumerable.Range(0, nights).Select(index => new BayDay
            {
                BayId = bay.Id,
                ProfileId = profile.Id,
                LocalDate = from.AddDays(index),
                MaxGrossG = 1_000_000,
                MaxCrates = 50
            }).ToArray();

            Db.BayDays.AddRange(days);
            await Db.SaveChangesAsync();

            DayIds = days.Select(d => d.Id).ToArray();

            foreach (var request in await Db.Requests.ToListAsync())
            {
                request.StorageFrom = from;
                request.StorageUntil = from.AddDays(nights);
            }

            foreach (var lot in await Db.Lots.ToListAsync())
                lot.PackingDetails = "Clean ventilated crates";

            foreach (var line in await Db.Set<QuoteLine>().ToListAsync())
            {
                line.PackingDetails = "Clean ventilated crates";
                line.StorageFeeBdt = nights * 10m;

                foreach (var day in days)
                {
                    line.StorageDays.Add(new QuoteStorageDay
                    {
                        BayDayId = day.Id,
                        BayId = bay.Id,
                        Date = day.LocalDate,
                        ProfileId = profile.Id,
                        ProfileRevision = profile.Revision,
                        GrossG = line.GrossG,
                        Crates = line.Crates,
                        FeeBdt = 10m
                    });
                }
            }
        }

        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        await RefreshBookingsAsync();
    }

    internal async Task RefreshBookingsAsync()
    {
        var orders = await Db.Set<SalesOrder>().AsNoTracking()
            .Include(o => o.Lines)
            .ThenInclude(l => l.QuoteLine)
            .ThenInclude(q => q.StorageDays)
            .OrderBy(o => o.Id)
            .ToArrayAsync();

        Market.Bookings.Clear();

        foreach (var order in orders)
        {
            Market.Bookings.Add(new BookedOrder(
                order.Id,
                order.RequestId,
                order.BuyerId,
                order.Lines.Select(line =>
                {
                    var quote = line.QuoteLine;

                    return new BookedSource(
                        line.Id,
                        quote.LotId,
                        quote.NetG,
                        quote.GrossG,
                        quote.Crates,
                        quote.FreightShareBdt,
                        quote.StorageDays.Select(day =>
                            new BookedDay(day.BayDayId, day.GrossG, day.Crates)).ToArray());
                }).ToArray()));
        }
    }

    internal Task ConfirmAsync() => Market.RunAsync(async unit =>
    {
        if (Market.Bookings.Count == 0)
        {
            await Market.PersistOrdersAsync();
            await RefreshBookingsAsync();
        }

        await ReservePlanAsync(unit, Market.FirstPlanId);
    });

    internal async Task ReservePlanAsync(AllocationUnit unit, long planId)
    {
        var plan = await unit.Scope.LockPlan(planId, CancellationToken.None);

        var orderIds = await unit.Db.Set<SalesOrder>()
            .Where(o => o.PlanId == planId)
            .Select(o => o.Id)
            .ToArrayAsync();

        var bookings = Market.Bookings
            .Where(b => orderIds.Contains(b.OrderId))
            .ToArray();

        await unit.Market.LockRequestsAndLotsAsync(
            unit.Scope,
            bookings.Select(b => b.RequestId).Order().ToArray(),
            bookings.SelectMany(b => b.Lines).Select(l => l.LotId).Distinct().Order().ToArray(),
            CancellationToken.None);

        var allocation = new LogisticsOrderAllocation(new LogisticsRepository(unit.Db));

        await allocation.LockTripFareAndDaysAsync(
            unit.Scope,
            TripId,
            Offers[planId],
            bookings.SelectMany(b => b.Lines)
                .SelectMany(l => l.Days)
                .Select(d => d.BayDayId)
                .Distinct()
                .Order()
                .ToArray(),
            CancellationToken.None);

        await unit.Market.ReserveLotsAsync(unit.Scope, bookings, CancellationToken.None);

        await allocation.ReserveTransportAsync(
            unit.Scope, planId, TripId, Offers[planId], bookings, CancellationToken.None);

        await unit.Market.FulfilRequestsAsync(unit.Scope, bookings, CancellationToken.None);

        plan.State = "Confirmed";
        await unit.Db.SaveChangesAsync();
    }

    public ValueTask DisposeAsync() => Market.DisposeAsync();
}