using HarvestBridge.Api.Platform.Identity;

namespace HarvestBridge.Api.Modules.Sales.Orders;

public sealed record BookedDay(long BayDayId, long GrossG, int Crates);
public sealed record BookedSource(long OrderLineId, long LotId, long NetG, long GrossG, int Crates,
    decimal FreightShareBdt, IReadOnlyList<BookedDay> Days);
public sealed record BookedOrder(long OrderId, long RequestId, int BuyerId, IReadOnlyList<BookedSource> Lines);

// Each adapter uses scope.Db, the caller's open transaction and no independent commit.
public interface IOrderFulfilment
{
    // Lock existing request rows, lots, trip/current fare and bay-days in that order, by ascending
    // key within each class. Hold the locks until the caller commits. Protect latest-fare replacement
    // under the same plan/trip locks. Subsequent ISalesMarketplace/ISalesLogistics reads use these locks.
    Task LockResourcesAsync(SalesScope scope, IReadOnlyList<long> requestIds, IReadOnlyList<long> lotIds,
        long tripId, long fareOfferId, IReadOnlyList<long> bayDayIds, CancellationToken ct);

    // Guard all resource decrements, insert per-order-line allocations/reservations and mark the exact
    // source requests Fulfilled. Any missing row or insufficient balance throws a SalesError and rolls back.
    Task BookAsync(SalesScope scope, long planId, long tripId, long fareOfferId,
        IReadOnlyList<BookedOrder> orders, CancellationToken ct);
}

public sealed record ReleasedResources(long NetG, long TripGrossG, int TripCrates, decimal FreightBdt,
    long BayDayGrossG, int BayDayCrates, IReadOnlyList<long> OutstandingLineIds)
{
    public static ReleasedResources None { get; } = new(0, 0, 0, 0m, 0, 0, []);
}

public sealed record OrderMilestone(long OrderLineId, string Kind, DateTime AtUtc);
public sealed record OrderProgress(IReadOnlyList<OrderMilestone> Milestones, bool ReceiptIssued,
    bool HasOpenIssue, bool HasOutstandingCustody, decimal AdvancesPaidBdt, decimal? BalanceDueBdt,
    decimal RefundableCreditBdt);

public interface IOrderAftercare
{
    // Reject a dispatched line before releasing anything. Release only still-unused allocations and
    // reservations once. A collected/occupied line stays outstanding until an operator records return.
    Task<ReleasedResources> ReleaseUnusedAsync(SalesScope scope, long planId, IReadOnlyList<long> lineIds,
        CancellationToken ct);

    // Insert or return this order's final financial cancellation under the plan lock. Preserve payments.
    Task RecordCancellationAsync(SalesScope scope, long orderId, CurrentActor actor, string reason,
        CancellationToken ct);

    // Only return receipt, settlement and physical evidence for this authorized order. Coordinates,
    // payment references, staff details and precise tracking data are outside this projection.
    Task<OrderProgress> ReadProgressAsync(SalesScope scope, long orderId, CancellationToken ct);
}
