using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.DAL.Repositories;

public sealed record LineSource(OrderLine Line, SalesOrder Order, SalesPlan Plan);
public sealed record CustodySource(long PlanId, long OrderId, long LotId, long NetG);
public sealed record DispatchedWeight(long OrderLineId, long? NetG);
public sealed record OccupiedLoad(long OrderLineId, long GrossG, int Crates);

// Reservations and physical handoff evidence for confirmed orders.
public sealed partial class LogisticsRepository
{
    public async Task<LineSource?> FindLineSourceAsync(long lineId, CancellationToken ct)
    {
        var line = await Db.Set<OrderLine>().AsNoTracking().Include(l => l.QuoteLine)
            .ThenInclude(q => q.StorageDays).SingleOrDefaultAsync(l => l.Id == lineId, ct);
        if (line is null) return null;
        var order = await Db.Set<SalesOrder>().AsNoTracking().SingleAsync(o => o.Id == line.OrderId, ct);
        var plan = await Db.Set<SalesPlan>().AsNoTracking().SingleAsync(p => p.Id == order.PlanId, ct);
        return new LineSource(line, order, plan);
    }

    public Task<CustodySource?> FindCustodySourceAsync(long lineId, CancellationToken ct) =>
        (from line in Db.Set<OrderLine>().AsNoTracking()
         join order in Db.Set<SalesOrder>() on line.OrderId equals order.Id
         join quote in Db.Set<QuoteLine>() on line.QuoteLineId equals quote.Id
         where line.Id == lineId
         select new CustodySource(order.PlanId, order.Id, quote.LotId, quote.NetG)).SingleOrDefaultAsync(ct);

    public Task<SalesOrder?> FindOrderAsync(long id, CancellationToken ct) =>
        Db.Set<SalesOrder>().SingleOrDefaultAsync(o => o.Id == id, ct);

    public Task<List<SalesOrder>> ListPlanOrdersAsync(long planId, CancellationToken ct) =>
        Db.Set<SalesOrder>().Where(o => o.PlanId == planId)
            .Include(o => o.Lines).ThenInclude(l => l.QuoteLine).ThenInclude(l => l.StorageDays)
            .Include(o => o.QuoteVersion).ThenInclude(q => q.Acceptance)
            .ToListAsync(ct);

    public Task<BuyerRequest> GetRequestAsync(long id, CancellationToken ct) =>
        Db.Requests.AsNoTracking().SingleAsync(r => r.Id == id, ct);

    public Task<Receipt?> FindOrderReceiptAsync(long orderId, CancellationToken ct) =>
        Db.Set<Receipt>().AsNoTracking().SingleOrDefaultAsync(r => r.OrderId == orderId, ct);

    public Task<LotAllocation?> FindLotAllocationAsync(long lineId, CancellationToken ct) =>
        Db.LotAllocations.SingleOrDefaultAsync(a => a.OrderLineId == lineId, ct);

    public Task<long[]> ListOrderLineIdsAsync(long orderId, CancellationToken ct) =>
        Db.Set<OrderLine>().Where(l => l.OrderId == orderId).OrderBy(l => l.Id).Select(l => l.Id).ToArrayAsync(ct);

    public Task<long[]> ListPlanLineIdsAsync(long planId, CancellationToken ct) =>
        (from line in Db.Set<OrderLine>()
         join order in Db.Set<SalesOrder>() on line.OrderId equals order.Id
         where order.PlanId == planId
         orderby line.Id
         select line.Id).ToArrayAsync(ct);

    public Task<long[]> ListTripPlanIdsAsync(long tripId, bool activeOnly, CancellationToken ct) =>
        (from reservation in Db.TripReservations
         join line in Db.Set<OrderLine>() on reservation.OrderLineId equals line.Id
         join order in Db.Set<SalesOrder>() on line.OrderId equals order.Id
         where reservation.TripId == tripId && (!activeOnly || reservation.State != "Released")
         select order.PlanId).Distinct().OrderBy(id => id).ToArrayAsync(ct);

    public Task<long[]> ListReservedDayIdsAsync(IReadOnlyList<long> lineIds, CancellationToken ct) =>
        Db.StorageReservations.Where(r => lineIds.Contains(r.OrderLineId))
            .Select(r => r.BayDayId).Distinct().OrderBy(id => id).ToArrayAsync(ct);

    public Task<long[]> ListDayBayIdsAsync(IReadOnlyList<long> bayDayIds, CancellationToken ct) =>
        Db.BayDays.AsNoTracking().Where(d => bayDayIds.Contains(d.Id))
            .Select(d => d.BayId).Distinct().OrderBy(id => id).ToArrayAsync(ct);

    public Task<TripReservation?> FindTripReservationAsync(long lineId, CancellationToken ct) =>
        Db.TripReservations.SingleOrDefaultAsync(r => r.OrderLineId == lineId, ct);

    public Task<List<TripReservation>> ListTripReservationsAsync(long tripId, CancellationToken ct) =>
        Db.TripReservations.Where(r => r.TripId == tripId).OrderBy(r => r.OrderLineId).ToListAsync(ct);

    public Task<List<TripReservation>> ListLineTripReservationsAsync(IReadOnlyList<long> lineIds, CancellationToken ct) =>
        Db.TripReservations.Where(r => lineIds.Contains(r.OrderLineId)).OrderBy(r => r.OrderLineId).ToListAsync(ct);

    public Task<List<StorageReservation>> ListLineStorageAsync(IReadOnlyList<long> lineIds, CancellationToken ct) =>
        Db.StorageReservations.Where(r => lineIds.Contains(r.OrderLineId)).ToListAsync(ct);

    public async Task<bool> HasReservationsAsync(IReadOnlyList<long> lineIds, CancellationToken ct) =>
        await Db.TripReservations.AnyAsync(r => lineIds.Contains(r.OrderLineId), ct) ||
        await Db.StorageReservations.AnyAsync(r => lineIds.Contains(r.OrderLineId), ct);

    // Produce is on the truck or in a bay, so it still needs a physical handoff.
    public async Task<bool> HasPhysicalCustodyAsync(IReadOnlyList<long> lineIds, CancellationToken ct) =>
        await Db.TripReservations.AnyAsync(r => lineIds.Contains(r.OrderLineId) &&
            (r.State == "Collected" || r.State == "Dispatched"), ct) ||
        await Db.StorageReservations.AnyAsync(r => lineIds.Contains(r.OrderLineId) && r.State == "Occupied", ct);

    public Task<long[]> ListStorageProviderIdsAsync(long lineId, CancellationToken ct) =>
        (from reservation in Db.StorageReservations
         join day in Db.BayDays on reservation.BayDayId equals day.Id
         join bay in Db.StorageBays on day.BayId equals bay.Id
         where reservation.OrderLineId == lineId
         select bay.ProviderId).Distinct().ToArrayAsync(ct);

    // One row per occupying line, including stays past their checkout date.
    public Task<OccupiedLoad[]> ListOccupiedLoadsAsync(long bayId, CancellationToken ct) =>
        (from reservation in Db.StorageReservations
         join day in Db.BayDays on reservation.BayDayId equals day.Id
         where day.BayId == bayId && reservation.State == "Occupied"
         select new { reservation.OrderLineId, reservation.GrossG, reservation.Crates }).Distinct()
            .Select(row => new OccupiedLoad(row.OrderLineId, row.GrossG, row.Crates)).ToArrayAsync(ct);

    public Task<HandlingEvent?> FindEventAsync(long lineId, string kind, CancellationToken ct) =>
        Db.HandlingEvents.SingleOrDefaultAsync(e => e.OrderLineId == lineId && e.Kind == kind, ct);

    public Task<string[]> ListEventKindsAsync(long lineId, CancellationToken ct) =>
        Db.HandlingEvents.Where(e => e.OrderLineId == lineId).Select(e => e.Kind).ToArrayAsync(ct);

    public Task<List<HandlingEvent>> ListEventsAsync(IReadOnlyList<long> lineIds, CancellationToken ct) =>
        Db.HandlingEvents.AsNoTracking().Where(e => lineIds.Contains(e.OrderLineId))
            .OrderBy(e => e.AtUtc).ThenBy(e => e.Id).ToListAsync(ct);

    public Task<Dictionary<long, HandlingEvent>> MapEventsAsync(IReadOnlyList<long> lineIds, string kind,
        CancellationToken ct) =>
        Db.HandlingEvents.Where(e => lineIds.Contains(e.OrderLineId) && e.Kind == kind)
            .ToDictionaryAsync(e => e.OrderLineId, ct);

    public Task<bool> HasDispatchEvidenceAsync(IReadOnlyList<long> lineIds, CancellationToken ct) =>
        Db.HandlingEvents.AnyAsync(e => lineIds.Contains(e.OrderLineId) &&
            (e.Kind == "Dispatched" || e.Kind == "Received"), ct);

    public Task<DispatchedWeight[]> ListDispatchedWeightsAsync(long orderId, CancellationToken ct) =>
        (from movement in Db.HandlingEvents.AsNoTracking()
         join line in Db.Set<OrderLine>() on movement.OrderLineId equals line.Id
         where line.OrderId == orderId && movement.Kind == "Dispatched"
         orderby line.Id
         select new DispatchedWeight(line.Id, movement.DispatchedNetG)).ToArrayAsync(ct);

    public Task<long?> FindDispatchedLineIdAsync(long planId, CancellationToken ct) =>
        (from movement in Db.HandlingEvents
         join line in Db.Set<OrderLine>() on movement.OrderLineId equals line.Id
         join order in Db.Set<SalesOrder>() on line.OrderId equals order.Id
         where order.PlanId == planId && movement.Kind == "Dispatched"
         orderby line.Id
         select (long?)line.Id).FirstOrDefaultAsync(ct);

    public void Add(TripReservation reservation) => Db.TripReservations.Add(reservation);
    public void Add(StorageReservation reservation) => Db.StorageReservations.Add(reservation);
    public void Add(HandlingEvent movement) => Db.HandlingEvents.Add(movement);
}
