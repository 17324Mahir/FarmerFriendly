using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Settlement;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed class LogisticsShipmentEvidence(LogisticsRepository repository) : ISettlementShipmentEvidence
{
    public async Task<IReadOnlyList<DispatchedLine>> GetDispatchFactsAsync(
        SalesScope scope, long orderId, CancellationToken ct)
    {
        repository.RequireContext(scope.Db);
        var facts = await repository.ListDispatchedWeightsAsync(orderId, ct);

        return facts.Select(f => new DispatchedLine(
            f.OrderLineId,
            f.NetG ?? throw new InvalidOperationException(
                "A dispatch event requires its net weight."))).ToArray();
    }

    public async Task AppendReceivedAsync(
        SalesScope scope, long orderId, IReadOnlyList<long> lineIds, CancellationToken ct)
    {
        repository.RequireScope(scope.Db);

        var order = await repository.FindOrderAsync(orderId, ct)
            ?? throw LogisticsOperations.Missing();

        var plan = await scope.LockPlan(order.PlanId, ct);

        var receipt = await repository.FindOrderReceiptAsync(orderId, ct)
            ?? throw new InvalidOperationException(
                "Persist the authorized receipt before recording receipt milestones.");

        if (receipt.IssuedBy != order.BuyerId)
            throw new InvalidOperationException(
                "The receipt actor must be the authenticated order buyer.");

        var expected = await repository.ListOrderLineIdsAsync(orderId, ct);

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

        var reservations = await repository.ListLineTripReservationsAsync(expected, ct);

        var dispatches = await repository.MapEventsAsync(expected, "Dispatched", ct);

        var received = await repository.MapEventsAsync(expected, "Received", ct);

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

            repository.Add(new HandlingEvent
            {
                OrderLineId = reservation.OrderLineId,
                Kind = "Received",
                ActorId = receipt.IssuedBy,
                AtUtc = receipt.IssuedAtUtc
            });
        }

        // Settlement owns the receipt, this flush, lifecycle evaluation and the outer commit.
        await repository.SaveChangesAsync(ct);
    }
}
