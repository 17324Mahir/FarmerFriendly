
using HarvestBridge.BLL.Services.Sales;

namespace HarvestBridge.BLL.Services.Marketplace
{
    // An in-process boundary for Logistics.
    // Required caller sequence in one shared transaction:
    // 1. Authorize and call LockSourcesAsync: plan, then all plan lots.
    // 2. Lock Logistics resources, record verified movements and SaveChanges.
    // 3. Call MarkCollectedAsync or ReturnToFarmerAsync.
    // 4. Call OrderLifecycle.UpdateFromEvidenceAsync and let the runner commit.
    // Physical evidence and stock must both roll back if any step fails.
    public interface IMarketplaceCustody
    {
        // Acquire this before Logistics locks or physical movement writes.
        Task LockSourcesAsync(
            SalesScope scope,
            long planId,
            IReadOnlyList<long> orderLineIds,
            CancellationToken ct);

        Task MarkCollectedAsync(
            SalesScope scope,
            long planId,
            IReadOnlyList<long> orderLineIds,
            CancellationToken ct);

        Task<long> ReturnToFarmerAsync(
            SalesScope scope,
            long planId,
            IReadOnlyList<long> orderLineIds,
            CancellationToken ct);
    }

    public interface IMarketplaceCustodyEvidence
    {
        // Ahnaf's adapter reads persisted, verified physical facts through
        // scope.Db in the same transaction.
        // Totals are whole net grams for this exact accepted source line.
        // HasDispatched stays true once dispatch or receipt has occurred.
        // Return null when there is no verified physical evidence.
        Task<MarketplaceCustodyFacts?> ReadAsync(
            SalesScope scope,
            long orderLineId,
            CancellationToken ct);
    }

    public class MarketplaceCustodyFacts
    {
        public long PlanId { get; init; }

        public long OrderId { get; init; }

        public long OrderLineId { get; init; }

        public long LotId { get; init; }

        public long CollectedG { get; init; }

        public long ReturnedG { get; init; }

        public bool HasDispatched { get; init; }
    }
}