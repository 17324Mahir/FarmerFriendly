using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Settlement;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed class LogisticsShipmentEvidence(LogisticsRepository repository) : ISettlementShipmentEvidence
{
    public async Task<IReadOnlyList<DispatchedLine>> GetDispatchFactsAsync(
        SalesScope scope, long orderId, CancellationToken ct)
    {
        var facts = await (from movement in scope.Db.HandlingEvents.AsNoTracking()
                           join line in scope.Db.Set<OrderLine>() on movement.OrderLineId equals line.Id
                           where line.OrderId == orderId && movement.Kind == "Dispatched"
                           orderby line.Id
                           select new { line.Id, movement.DispatchedNetG }).ToArrayAsync(ct);

        return facts.Select(f => new DispatchedLine(
            f.Id,
            f.DispatchedNetG ?? throw new InvalidOperationException(
                "A dispatch event requires its net weight."))).ToArray();
    }

    public async Task AppendReceivedAsync(
        SalesScope scope, long orderId, IReadOnlyList<long> lineIds, CancellationToken ct)
    {
        repository.RequireScope(scope.Db);

        var order = await scope.Db.Set<SalesOrder>()
            .SingleOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw LogisticsOperations.Missing();

        var plan = await scope.LockPlan(order.PlanId, ct);

        var receipt = await scope.Db.Set<Receipt>()
            .AsNoTracking()
            .SingleOrDefaultAsync(r => r.OrderId == orderId, ct)
            ?? throw new InvalidOperationException(
                "Persist the authorized receipt before recording receipt milestones.");

        if (receipt.IssuedBy != order.BuyerId)
            throw new InvalidOperationException(
                "The receipt actor must be the authenticated order buyer.");

        var expected = await scope.Db.Set<OrderLine>()
            .Where(l => l.OrderId == orderId)
            .OrderBy(l => l.Id)
            .Select(l => l.Id)
            .ToArrayAsync(ct);

        if (expected.Length == 0 ||
            lineIds.Distinct().Count() != lineIds.Count ||
            !expected.SequenceEqual(lineIds.Order()))
        {
            throw LogisticsOperations.Conflict(
                "invalid_receipt_lines",
                "Receipt milestones must cover this order's exact source lines.");
        }

        _ = await repository.LockTripAsync(plan.TripId, ct)
            ?? throw LogisticsOperations.Missing();

        var reservations = await scope.Db.TripReservations
            .Where(r => expected.Contains(r.OrderLineId))
            .ToListAsync(ct);

        var dispatches = await scope.Db.HandlingEvents
            .Where(e => expected.Contains(e.OrderLineId) && e.Kind == "Dispatched")
            .ToDictionaryAsync(e => e.OrderLineId, ct);

        var received = await scope.Db.HandlingEvents
            .Where(e => expected.Contains(e.OrderLineId) && e.Kind == "Received")
            .ToDictionaryAsync(e => e.OrderLineId, ct);

        if (reservations.Count != expected.Length ||
            dispatches.Count != expected.Length ||
            reservations.Any(r =>
                r.TripId != plan.TripId ||
                r.State is not ("Dispatched" or "Received")))
        {
            throw LogisticsOperations.Conflict(
                "dispatch_required",
                "Every received line must have persisted dispatch evidence.");
        }

        foreach (var reservation in reservations)
        {
            if (received.TryGetValue(reservation.OrderLineId, out var prior))
            {
                if (prior.ActorId != receipt.IssuedBy ||
                    reservation.State != "Received")
                {
                    throw new InvalidOperationException(
                        "Receipt evidence is inconsistent.");
                }

                continue;
            }

            reservation.State = "Received";

            scope.Db.HandlingEvents.Add(new HandlingEvent
            {
                OrderLineId = reservation.OrderLineId,
                Kind = "Received",
                ActorId = receipt.IssuedBy,
                AtUtc = receipt.IssuedAtUtc
            });
        }

        // Settlement owns the receipt, this flush, lifecycle evaluation and the outer commit.
        await scope.Db.SaveChangesAsync(ct);
    }
}