using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed class LogisticsOrderAllocation(LogisticsRepository repository) : ILogisticsOrderAllocation
{
    public async Task LockTripFareAndDaysAsync(SalesScope scope, long tripId, long fareOfferId,
        IReadOnlyList<long> bayDayIds, CancellationToken ct)
    {
        repository.RequireScope(scope.Db);
        _ = await repository.LockTripAsync(tripId, ct) ?? throw LogisticsOperations.Missing();
        var offer = await scope.Db.FareOffers.AsNoTracking().SingleOrDefaultAsync(f => f.Id == fareOfferId, ct);
        if (offer is null || offer.TripId != tripId)
            throw LogisticsOperations.Conflict("fare_superseded", "The approved fare does not belong to this trip.");
        var latest = await scope.Db.FareOffers.Where(f => f.PlanId == offer.PlanId && f.TripId == tripId)
            .OrderByDescending(f => f.Revision).Select(f => f.Id).FirstAsync(ct);
        if (latest != fareOfferId)
            throw LogisticsOperations.Conflict("fare_superseded", "Issue and accept a new quote round using the latest approved fare.");
        await LogisticsOperations.LockDaysAsync(repository, bayDayIds, ct);
    }

    public async Task ReserveTransportAsync(SalesScope scope, long planId, long tripId, long fareOfferId,
        IReadOnlyList<BookedOrder> orders, CancellationToken ct)
    {
        repository.RequireScope(scope.Db);
        try
        {
            await ReserveCoreAsync(scope, planId, tripId, fareOfferId, orders, ct);
        }
        catch (OverflowException)
        {
            throw LogisticsOperations.Conflict("capacity_overflow", "The combined shipment exceeds supported capacity.");
        }
    }

    private async Task ReserveCoreAsync(SalesScope scope, long planId, long tripId, long fareOfferId,
        IReadOnlyList<BookedOrder> orders, CancellationToken ct)
    {
        var db = scope.Db;
        var plan = await db.Set<SalesPlan>().SingleOrDefaultAsync(p => p.Id == planId, ct)
            ?? throw LogisticsOperations.Missing();
        var trip = await repository.LockTripAsync(tripId, ct) ?? throw LogisticsOperations.Missing();

        if (plan.State != "Quoted" || plan.TripId != trip.Id || trip.Status != "Open" ||
            trip.CoordinatorId != plan.CoordinatorId)
            throw LogisticsOperations.Conflict("trip_unavailable", "The accepted plan cannot book this trip.");

        var provider = await (from vehicle in db.Vehicles
                              join owner in db.Providers on vehicle.ProviderId equals owner.Id
                              where vehicle.Id == trip.VehicleId
                              select owner).SingleAsync(ct);

        if (!provider.IsActive || provider.Kind != "Transport" || provider.CooperativeId != plan.CooperativeId)
            throw LogisticsOperations.Conflict("trip_unavailable", "The trip provider is unavailable.");

        var offer = await db.FareOffers.Where(f => f.PlanId == planId && f.TripId == tripId)
            .OrderByDescending(f => f.Revision).FirstOrDefaultAsync(ct);

        if (offer is null || offer.Id != fareOfferId)
            throw LogisticsOperations.Conflict("fare_superseded", "The approved fare has changed.");

        var persisted = await db.Set<SalesOrder>().Where(o => o.PlanId == planId)
            .Include(o => o.Lines).ThenInclude(l => l.QuoteLine).ThenInclude(l => l.StorageDays)
            .Include(o => o.QuoteVersion).ThenInclude(q => q.Acceptance)
            .ToListAsync(ct);

        if (orders.Count == 0 || orders.Select(o => o.OrderId).Distinct().Count() != orders.Count ||
            !persisted.Select(o => o.Id).Order().SequenceEqual(orders.Select(o => o.OrderId).Order()))
            throw LogisticsOperations.Conflict("invalid_booking", "Book exactly the persisted accepted orders for this plan.");

        var bookedLines = new List<(BookedSource Booked, OrderLine Line)>();

        foreach (var booked in orders)
        {
            var order = persisted.Single(o => o.Id == booked.OrderId);
            var quote = order.QuoteVersion;

            if (order.RequestId != booked.RequestId || order.BuyerId != booked.BuyerId ||
                quote.Acceptance is null || quote.Acceptance.AcceptedBy != order.BuyerId ||
                quote.FareOfferId != offer.Id || quote.TripId != trip.Id || quote.Round != plan.Round ||
                quote.BuyerId != order.BuyerId || quote.TripDestination != trip.Destination ||
                quote.PickupFromUtc != trip.PickupFromUtc || quote.PickupToUtc != trip.PickupToUtc ||
                quote.DeliverFromUtc != trip.DeliverFromUtc || quote.DeliverToUtc != trip.DeliverToUtc)
                throw LogisticsOperations.Conflict("quote_superseded", "The booking must match the currently accepted trip and fare.");

            var request = await db.Requests.AsNoTracking().SingleAsync(r => r.Id == order.RequestId, ct);

            if (request.CooperativeId != plan.CooperativeId || request.Revision != quote.RequestRevision ||
                request.AssignedCoordinatorId != plan.CoordinatorId || request.Status != "Open")
                throw LogisticsOperations.Conflict("quote_superseded", "The buyer request changed after quotation.");

            if (booked.Lines.Count == 0 || booked.Lines.Select(l => l.OrderLineId).Distinct().Count() != booked.Lines.Count ||
                !order.Lines.Select(l => l.Id).Order().SequenceEqual(booked.Lines.Select(l => l.OrderLineId).Order()))
                throw LogisticsOperations.Conflict("invalid_booking", "Each accepted source line must be booked exactly once.");

            foreach (var source in booked.Lines)
            {
                var line = order.Lines.Single(l => l.Id == source.OrderLineId);
                var frozen = line.QuoteLine;

                if (line.QuoteVersionId != quote.Id || frozen.QuoteVersionId != quote.Id ||
                    source.LotId != frozen.LotId || source.NetG != frozen.NetG ||
                    source.GrossG != frozen.GrossG || source.Crates != frozen.Crates ||
                    source.FreightShareBdt != frozen.FreightShareBdt ||
                    source.NetG <= 0 || source.GrossG < source.NetG || source.Crates <= 0 ||
                    source.FreightShareBdt < 0 ||
                    source.Days.Select(d => d.BayDayId).Distinct().Count() != source.Days.Count)
                    throw LogisticsOperations.Conflict("invalid_booking", "Booking quantities must match the accepted source line.");

                var submittedDays = source.Days.OrderBy(d => d.BayDayId)
                    .Select(d => (d.BayDayId, d.GrossG, d.Crates));

                var frozenDays = frozen.StorageDays.OrderBy(d => d.BayDayId)
                    .Select(d => (d.BayDayId, d.GrossG, d.Crates));

                if (!submittedDays.SequenceEqual(frozenDays))
                    throw LogisticsOperations.Conflict("invalid_booking", "Storage booking must match the accepted dates and load.");

                ValidateStay(request, frozen);
                bookedLines.Add((source, line));
            }
        }

        var lineIds = bookedLines.Select(l => l.Line.Id).ToArray();

        if (lineIds.Distinct().Count() != lineIds.Length ||
            await db.TripReservations.AnyAsync(r => lineIds.Contains(r.OrderLineId), ct) ||
            await db.StorageReservations.AnyAsync(r => lineIds.Contains(r.OrderLineId), ct))
            throw LogisticsOperations.Conflict("already_booked", "A source line already has a logistics reservation.");

        var gross = bookedLines.Sum(l => l.Booked.GrossG);
        var crates = bookedLines.Sum(l => l.Booked.Crates);
        var freight = bookedLines.Sum(l => l.Booked.FreightShareBdt);

        if (freight != offer.AmountBdt)
            throw LogisticsOperations.Conflict("fare_mismatch", "Accepted line freight shares must equal the approved fare portion.");

        if (gross > trip.MaxGrossG - trip.UsedGrossG || crates > trip.MaxCrates - trip.UsedCrates)
            throw LogisticsOperations.Conflict("trip_capacity", "The trip no longer has both required capacity dimensions.");

        if (freight > trip.FareBudgetBdt - trip.CommittedFareBdt)
            throw LogisticsOperations.Conflict("fare_budget", "The remaining trip fare budget is insufficient.");

        var allDays = bookedLines.SelectMany(l => l.Line.QuoteLine.StorageDays).ToArray();
        var days = await LogisticsOperations.LockDaysAsync(repository, allDays.Select(d => d.BayDayId), ct);

        foreach (var pair in bookedLines)
        {
            var frozen = pair.Line.QuoteLine;

            foreach (var accepted in frozen.StorageDays)
            {
                var day = days[accepted.BayDayId];
                var bay = await db.StorageBays.SingleAsync(b => b.Id == day.BayId, ct);
                var owner = await db.Providers.SingleAsync(p => p.Id == bay.ProviderId, ct);
                var profile = await db.StorageProfiles.SingleAsync(p => p.Id == day.ProfileId, ct);

                if (!bay.IsActive || !owner.IsActive || owner.Kind != "Storage" ||
                    owner.CooperativeId != plan.CooperativeId || profile.ProviderId != bay.ProviderId ||
                    day.BayId != accepted.BayId || day.LocalDate != accepted.Date ||
                    day.ProfileId != accepted.ProfileId || profile.Revision != accepted.ProfileRevision ||
                    accepted.GrossG != frozen.GrossG || accepted.Crates != frozen.Crates ||
                    !StorageHandlingFactory.For(profile).Eligible(LogisticsOperations.FrozenLot(frozen, plan.CooperativeId)))
                    throw LogisticsOperations.Conflict("storage_profile", "A booked storage day or approved handling profile changed.");
            }
        }

        foreach (var demand in allDays.GroupBy(d => d.BayDayId))
        {
            var day = days[demand.Key];

            if (demand.Sum(d => d.GrossG) > day.MaxGrossG - day.UsedGrossG ||
                demand.Sum(d => d.Crates) > day.MaxCrates - day.UsedCrates)
                throw LogisticsOperations.Conflict("storage_capacity", "At least one storage day no longer has sufficient capacity.");
        }

        // All validation precedes writes. Rowversions and SQL CHECK constraints also guard these locked rows.
        trip.UsedGrossG = checked(trip.UsedGrossG + gross);
        trip.UsedCrates = checked(trip.UsedCrates + crates);
        trip.CommittedFareBdt += freight;

        foreach (var demand in allDays.GroupBy(d => d.BayDayId))
        {
            var day = days[demand.Key];
            day.UsedGrossG = checked(day.UsedGrossG + demand.Sum(d => d.GrossG));
            day.UsedCrates = checked(day.UsedCrates + demand.Sum(d => d.Crates));
        }

        foreach (var pair in bookedLines)
        {
            var source = pair.Booked;

            db.TripReservations.Add(new TripReservation
            {
                TripId = tripId,
                OrderLineId = source.OrderLineId,
                FareOfferId = fareOfferId,
                GrossG = source.GrossG,
                Crates = source.Crates,
                FreightShareBdt = source.FreightShareBdt
            });

            foreach (var day in pair.Line.QuoteLine.StorageDays)
                db.StorageReservations.Add(new StorageReservation
                {
                    OrderLineId = source.OrderLineId,
                    BayDayId = day.BayDayId,
                    ProfileId = day.ProfileId,
                    GrossG = day.GrossG,
                    Crates = day.Crates
                });
        }

        await db.SaveChangesAsync(ct);
    }

    private static void ValidateStay(BuyerRequest request, QuoteLine line)
    {
        var days = line.StorageDays.OrderBy(d => d.Date).ToArray();

        if (request.StorageFrom is null && request.StorageUntil is null)
        {
            if (days.Length != 0)
                throw LogisticsOperations.Conflict("storage_dates", "This request did not accept a storage stay.");
            return;
        }

        if (request.StorageFrom is not { } from || request.StorageUntil is not { } until || until <= from ||
            days.Length != until.DayNumber - from.DayNumber ||
            days.Select(d => d.BayId).Distinct().Count() != 1 ||
            days.Select(d => d.ProfileId).Distinct().Count() != 1)
            throw LogisticsOperations.Conflict("storage_dates", "The entire accepted stay needs one bay and profile on every occupied date.");

        for (var i = 0; i < days.Length; i++)
            if (days[i].Date != from.AddDays(i))
                throw LogisticsOperations.Conflict("storage_dates", "Storage dates must include arrival and exclude checkout.");
    }

    public async Task<TransportRelease> ReleaseUnusedTransportAsync(SalesScope scope, long planId,
        IReadOnlyList<long> lineIds, CancellationToken ct)
    {
        repository.RequireScope(scope.Db);

        var db = scope.Db;
        var expected = await LogisticsOperations.PlanLineIdsAsync(db, planId, ct);

        if (lineIds.Count == 0 || lineIds.Distinct().Count() != lineIds.Count || lineIds.Except(expected).Any())
            throw LogisticsOperations.Conflict("invalid_release", "Every release line must belong to the locked plan.");

        var plan = await db.Set<SalesPlan>().SingleAsync(p => p.Id == planId, ct);
        var trip = await repository.LockTripAsync(plan.TripId, ct) ?? throw LogisticsOperations.Missing();

        var rows = await db.TripReservations.Where(r => lineIds.Contains(r.OrderLineId))
            .OrderBy(r => r.OrderLineId).ToListAsync(ct);

        var storage = await db.StorageReservations.Where(r => lineIds.Contains(r.OrderLineId))
            .ToListAsync(ct);

        var days = await LogisticsOperations.LockDaysAsync(repository, storage.Select(r => r.BayDayId), ct);

        if (rows.Count != lineIds.Count || rows.Any(r => r.TripId != trip.Id))
            throw LogisticsOperations.Conflict("invalid_release", "Reservation evidence is incomplete.");

        if (rows.Any(r => r.State is "Dispatched" or "Received") ||
            await db.HandlingEvents.AnyAsync(e => lineIds.Contains(e.OrderLineId) &&
                (e.Kind == "Dispatched" || e.Kind == "Received"), ct))
            throw LogisticsOperations.Conflict("already_dispatched", "A dispatched line requires the coordinator's resolution workflow.");

        var newly = new List<long>();
        var outstanding = new List<long>();
        var closed = new List<long>();

        long tripGrams = 0, dayGrams = 0;
        int tripCrates = 0, dayCrates = 0;
        decimal freight = 0;

        foreach (var row in rows)
        {
            var stay = storage.Where(r => r.OrderLineId == row.OrderLineId).ToArray();

            if (row.State == "Held")
            {
                if (stay.Any(r => r.State == "Occupied"))
                    throw new InvalidOperationException("An uncollected line cannot occupy storage.");

                row.State = "Released";
                newly.Add(row.OrderLineId);

                tripGrams = checked(tripGrams + row.GrossG);
                tripCrates = checked(tripCrates + row.Crates);
                freight += row.FreightShareBdt;
            }
            else if (row.State == "Collected")
                outstanding.Add(row.OrderLineId);
            else if (row.State == "Released")
            {
                if (stay.Any(r => r.State == "Occupied"))
                    throw new InvalidOperationException("A returned line cannot retain storage custody.");

                closed.Add(row.OrderLineId);
            }
            else
                throw new InvalidOperationException("Unknown trip reservation state.");

            // Unused day capacity can be released while physically collected produce still awaits return.
            foreach (var reservation in stay.Where(r => r.State == "Held"))
            {
                var day = days[reservation.BayDayId];

                if (day.UsedGrossG < reservation.GrossG || day.UsedCrates < reservation.Crates)
                    throw new InvalidOperationException("Storage reservation counters are inconsistent.");

                day.UsedGrossG -= reservation.GrossG;
                day.UsedCrates -= reservation.Crates;
                reservation.State = "Released";

                dayGrams = checked(dayGrams + reservation.GrossG);
                dayCrates = checked(dayCrates + reservation.Crates);
            }
        }

        if (trip.UsedGrossG < tripGrams || trip.UsedCrates < tripCrates || trip.CommittedFareBdt < freight)
            throw new InvalidOperationException("Trip reservation counters are inconsistent.");

        trip.UsedGrossG -= tripGrams;
        trip.UsedCrates -= tripCrates;
        trip.CommittedFareBdt -= freight;

        await db.SaveChangesAsync(ct);

        return new TransportRelease(
            newly, outstanding, closed, tripGrams, tripCrates, freight, dayGrams, dayCrates);
    }

    public async Task<ShipmentProgress> ShipmentProgressAsync(
        SalesScope scope, long orderId, CancellationToken ct)
    {
        var lines = await scope.Db.Set<OrderLine>()
            .Where(l => l.OrderId == orderId)
            .Select(l => l.Id)
            .ToArrayAsync(ct);

        var events = await scope.Db.HandlingEvents.AsNoTracking()
            .Where(e => lines.Contains(e.OrderLineId))
            .OrderBy(e => e.AtUtc).ThenBy(e => e.Id)
            .Select(e => new OrderMilestone(e.OrderLineId, e.Kind, e.AtUtc))
            .ToArrayAsync(ct);

        var physical =
            await scope.Db.TripReservations.AnyAsync(r => lines.Contains(r.OrderLineId) &&
                (r.State == "Collected" || r.State == "Dispatched"), ct) ||
            await scope.Db.StorageReservations.AnyAsync(r => lines.Contains(r.OrderLineId) &&
                r.State == "Occupied", ct);

        return new ShipmentProgress(orderId, events, physical);
    }
}