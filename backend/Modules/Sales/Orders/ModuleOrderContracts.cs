using HarvestBridge.Api.Modules.Sales.Orders;
using HarvestBridge.Api.Platform.Identity;

namespace HarvestBridge.Api.Modules.Sales.Contracts;

public interface IMarketplaceOrderAllocation
{
    // Lock the requested rows, then their lots in the supplied key order until commit.
    Task LockRequestsAndLotsAsync(SalesScope scope, IReadOnlyList<long> requestIds,
        IReadOnlyList<long> lotIds, CancellationToken ct);
    Task ReserveLotsAsync(SalesScope scope, IReadOnlyList<BookedOrder> orders, CancellationToken ct);
    Task FulfilRequestsAsync(SalesScope scope, IReadOnlyList<BookedOrder> orders, CancellationToken ct);

    // Before logistics takes trip/day locks, lock allocated lots in lot-ID order for these lines.
    Task LockStockForReleaseAsync(SalesScope scope, IReadOnlyList<long> lineIds, CancellationToken ct);
    // Guard Reserved -> Released, restore each allocation exactly once and return the actual net grams.
    Task<long> ReleaseUnusedStockAsync(SalesScope scope, IReadOnlyList<long> unusedLineIds, CancellationToken ct);
}

public sealed record TransportRelease(IReadOnlyList<long> NewlyReleasedLineIds, IReadOnlyList<long> OutstandingLineIds,
    IReadOnlyList<long> PreviouslyClosedLineIds, long TripGrossG, int TripCrates, decimal FreightBdt,
    long BayDayGrossG, int BayDayCrates);
public sealed record ShipmentProgress(long OrderId, IReadOnlyList<OrderMilestone> Milestones, bool HasOutstandingCustody);

public interface ILogisticsOrderAllocation
{
    Task LockTripFareAndDaysAsync(SalesScope scope, long tripId, long fareOfferId,
        IReadOnlyList<long> bayDayIds, CancellationToken ct);
    Task ReserveTransportAsync(SalesScope scope, long planId, long tripId, long fareOfferId,
        IReadOnlyList<BookedOrder> orders, CancellationToken ct);
    // Reject any dispatched line. Classify every supplied line exactly once: genuinely unused,
    // still in physical custody, or previously released/returned. All movements share scope.Db.
    Task<TransportRelease> ReleaseUnusedTransportAsync(SalesScope scope, long planId, IReadOnlyList<long> lineIds,
        CancellationToken ct);
    Task<ShipmentProgress> ShipmentProgressAsync(SalesScope scope, long orderId, CancellationToken ct);
}

public sealed record SettlementProgress(long OrderId, bool ReceiptIssued, bool HasOpenIssue, decimal AdvancesPaidBdt,
    decimal? BalanceDueBdt, decimal RefundableCreditBdt);

public interface ISettlementOrders
{
    Task RecordCancellationAsync(SalesScope scope, long orderId, CurrentActor actor, string reason, CancellationToken ct);
    Task<SettlementProgress> SettlementProgressAsync(SalesScope scope, long orderId, CancellationToken ct);
}
