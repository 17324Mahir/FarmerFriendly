using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Marketplace
{
    public class MarketplaceCustody : IMarketplaceCustody
    {
        private readonly LotAllocationRepository repository;

        public MarketplaceCustody(LotAllocationRepository repository)
        {
            this.repository = repository;
        }

        public async Task LockSourcesAsync(
            SalesScope scope,
            long planId,
            IReadOnlyList<long> orderLineIds,
            CancellationToken ct)
        {
            await LockBatch(scope, planId, orderLineIds, ct);
        }

        public async Task MarkCollectedAsync(
            SalesScope scope,
            long planId,
            IReadOnlyList<long> orderLineIds,
            CancellationToken ct)
        {
            var batch = await LockBatch(scope, planId, orderLineIds, ct);
            var evidence = scope.Port<IMarketplaceCustodyEvidence>();

            foreach (var allocation in batch.Allocations)
            {
                var facts = await ReadEvidence(
                    scope, evidence, batch.Sources[allocation.OrderLineId], ct);

                if (facts.CollectedG != allocation.AllocatedG ||
                    facts.ReturnedG != 0)
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "custody_evidence_required",
                        "Verify collection of the entire allocated source first.");
                }

                if (allocation.State is not ("Reserved" or "Collected") ||
                    (allocation.State == "Reserved" &&
                     batch.Plan.State != "Confirmed"))
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "allocation_conflict",
                        "This source cannot move into collection.");
                }
            }

            var now = MarketplaceAllocationRules.Now();

            foreach (var allocation in batch.Allocations
                .Where(allocation => allocation.State == "Reserved"))
            {
                allocation.State = "Collected";
                allocation.UpdatedAtUtc = now;
            }

            // Reservation already subtracted these grams.
            await repository.SaveChangesAsync(ct);
        }

        public async Task<long> ReturnToFarmerAsync(
            SalesScope scope,
            long planId,
            IReadOnlyList<long> orderLineIds,
            CancellationToken ct)
        {
            var batch = await LockBatch(scope, planId, orderLineIds, ct);
            var evidence = scope.Port<IMarketplaceCustodyEvidence>();

            foreach (var allocation in batch.Allocations)
            {
                var facts = await ReadEvidence(
                    scope, evidence, batch.Sources[allocation.OrderLineId], ct);

                if (facts.CollectedG != allocation.AllocatedG ||
                    facts.ReturnedG != allocation.AllocatedG)
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "custody_evidence_required",
                        "Verify the full physical return to the farmer first.");
                }

                if (allocation.State is not ("Collected" or "Returned") ||
                    (allocation.State == "Collected" &&
                     batch.Plan.State is not ("Confirmed" or "CancelPending")))
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "allocation_conflict",
                        "Only collected stock can be returned to the farmer.");
                }
            }

            var returned = batch.Allocations
                .Where(allocation => allocation.State == "Collected")
                .ToArray();

            var restored = MarketplaceAllocationRules.Total(
                returned.Select(allocation => allocation.AllocatedG));

            var balances = returned.GroupBy(allocation => allocation.LotId)
                .ToDictionary(
                    group => group.Key,
                    group => MarketplaceAllocationRules.RestoredBalance(
                        repository.LockedLot(group.Key),
                        MarketplaceAllocationRules.Total(
                            group.Select(allocation => allocation.AllocatedG))));

            foreach (var balance in balances)
            {
                repository.LockedLot(balance.Key).AvailableG = balance.Value;
            }

            var now = MarketplaceAllocationRules.Now();

            foreach (var allocation in returned)
            {
                allocation.State = "Returned";
                allocation.UpdatedAtUtc = now;
            }

            // Withdrawal and fulfilled request history remain intact.
            await repository.SaveChangesAsync(ct);
            return restored;
        }

        private async Task<CustodyBatch> LockBatch(
            SalesScope scope,
            long planId,
            IReadOnlyList<long> orderLineIds,
            CancellationToken ct)
        {
            repository.RequireContext(scope.Db);

            if (planId <= 0 || orderLineIds.Count == 0)
            {
                throw MarketplaceAllocationRules.Conflict(
                    "invalid_booking",
                    "Supply a plan and at least one order line.");
            }

            var plan = await scope.LockPlan(planId, ct);
            var ids = orderLineIds.ToArray();
            var orders = await repository.ReadPlanOrdersAsync(planId, ct);
            var sources = MarketplaceAllocationRules.Sources(orders, ids);

            if (sources.Values.Any(source =>
                source.Order.PlanId != plan.Id ||
                source.Order.Plan.CooperativeId != plan.CooperativeId))
            {
                throw MarketplaceAllocationRules.Conflict(
                    "invalid_booking",
                    "Every source must belong to the specified plan.");
            }

            // Lock all plan lots so later cancellation finalization keeps
            // ascending lock order even when this action handles a subset.
            await repository.LockLotsAsync(
                orders.SelectMany(order => order.Lines)
                    .Select(line => line.QuoteLine.LotId)
                    .Distinct().OrderBy(id => id).ToArray(),
                ct);

            var allocations = await repository.ReadAllocationsAsync(ids, ct);

            if (allocations.Count != ids.Length)
            {
                throw MarketplaceAllocationRules.Conflict(
                    "allocation_conflict",
                    "An order line has no stock allocation.");
            }

            foreach (var allocation in allocations)
            {
                MarketplaceAllocationRules.RequireAllocation(
                    allocation, sources[allocation.OrderLineId]);

                if (repository.LockedLot(allocation.LotId).CooperativeId !=
                    plan.CooperativeId)
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "allocation_conflict",
                        "The source belongs to another cooperative.");
                }
            }

            return new CustodyBatch(plan, sources, allocations);
        }

        private static async Task<MarketplaceCustodyFacts> ReadEvidence(
            SalesScope scope,
            IMarketplaceCustodyEvidence evidence,
            AllocationSource source,
            CancellationToken ct)
        {
            var facts = await evidence.ReadAsync(scope, source.Line.Id, ct)
                ?? throw MarketplaceAllocationRules.Conflict(
                    "custody_evidence_required",
                    "Verified physical movement evidence is required.");

            if (facts.PlanId != source.Order.PlanId ||
                facts.OrderId != source.Order.Id ||
                facts.OrderLineId != source.Line.Id ||
                facts.LotId != source.QuoteLine.LotId ||
                facts.CollectedG < 0 ||
                facts.ReturnedG < 0)
            {
                throw MarketplaceAllocationRules.Conflict(
                    "evidence_conflict",
                    "The physical evidence does not match the accepted source.");
            }

            if (facts.HasDispatched)
            {
                throw MarketplaceAllocationRules.Conflict(
                    "already_dispatched",
                    "Dispatched produce cannot return to available stock through this action.");
            }

            return facts;
        }

        private class CustodyBatch
        {
            internal CustodyBatch(
                SalesPlan plan,
                Dictionary<long, AllocationSource> sources,
                List<LotAllocation> allocations)
            {
                Plan = plan;
                Sources = sources;
                Allocations = allocations;
            }

            internal SalesPlan Plan { get; }

            internal Dictionary<long, AllocationSource> Sources { get; }

            internal List<LotAllocation> Allocations { get; }
        }
    }
}