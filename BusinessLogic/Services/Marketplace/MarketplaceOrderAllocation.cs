using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Marketplace
{
    public class MarketplaceOrderAllocation : IMarketplaceOrderAllocation
    {
        private readonly LotAllocationRepository repository;

        public MarketplaceOrderAllocation(LotAllocationRepository repository)
        {
            this.repository = repository;
        }

        public Task LockRequestsAndLotsAsync(
            SalesScope scope,
            IReadOnlyList<long> requestIds,
            IReadOnlyList<long> lotIds,
            CancellationToken ct)
        {
            repository.RequireContext(scope.Db);
            return repository.LockRequestsAndLotsAsync(requestIds, lotIds, ct);
        }

        public async Task ReserveLotsAsync(
            SalesScope scope,
            IReadOnlyList<BookedOrder> orders,
            CancellationToken ct)
        {
            repository.RequireContext(scope.Db);
            var sources = await BookingSources(orders, ct);
            var lineIds = sources.Keys.OrderBy(id => id).ToArray();

            foreach (var order in orders)
            {
                repository.LockedRequest(order.RequestId);
            }

            foreach (var source in sources.Values)
            {
                repository.LockedLot(source.QuoteLine.LotId);
            }

            var previous = await repository.ReadAllocationsAsync(lineIds, ct);

            // A complete identical reservation replay changes no balances.
            // Partial or closed allocations cannot be rebooked.
            if (previous.Count > 0)
            {
                if (previous.Count != lineIds.Length)
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "allocation_conflict",
                        "The booking contains a partial existing allocation.");
                }

                foreach (var allocation in previous)
                {
                    MarketplaceAllocationRules.RequireAllocation(
                        allocation, sources[allocation.OrderLineId]);

                    if (allocation.State != "Reserved")
                    {
                        throw MarketplaceAllocationRules.Conflict(
                            "allocation_conflict",
                            "This order line has already left the reserved state.");
                    }
                }

                return;
            }

            foreach (var order in sources.Values
                .Select(source => source.Order)
                .DistinctBy(order => order.Id))
            {
                var request = repository.LockedRequest(order.RequestId);
                MarketplaceAllocationRules.RequireCurrentRequest(request, order);

                if (request.Status != "Open" ||
                    order.Plan.State != "Quoted" ||
                    order.Plan.Round != order.QuoteVersion.Round)
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "quote_superseded",
                        "Only an open request in the current quote round can be booked.");
                }
            }

            var amounts = sources.Values
                .GroupBy(source => source.QuoteLine.LotId)
                .ToDictionary(
                    group => group.Key,
                    group => MarketplaceAllocationRules.Total(
                        group.Select(source => source.QuoteLine.NetG)));

            // Validate the whole batch before changing tracked entities.
            foreach (var source in sources.Values)
            {
                MarketplaceAllocationRules.RequireCurrentLot(
                    repository.LockedLot(source.QuoteLine.LotId), source);
            }

            foreach (var amount in amounts)
            {
                if (repository.LockedLot(amount.Key).AvailableG < amount.Value)
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "stock_unavailable",
                        "The lot has insufficient available stock.");
                }
            }

            foreach (var amount in amounts)
            {
                repository.LockedLot(amount.Key).AvailableG -= amount.Value;
            }

            var now = MarketplaceAllocationRules.Now();

            foreach (var source in sources.Values.OrderBy(source => source.Line.Id))
            {
                repository.Add(new LotAllocation
                {
                    OrderLineId = source.Line.Id,
                    LotId = source.QuoteLine.LotId,
                    AllocatedG = source.QuoteLine.NetG,
                    State = "Reserved",
                    UpdatedAtUtc = now
                });
            }

            // This flush remains inside Sales' transaction.
            await repository.SaveChangesAsync(ct);
        }

        public async Task FulfilRequestsAsync(
            SalesScope scope,
            IReadOnlyList<BookedOrder> orders,
            CancellationToken ct)
        {
            repository.RequireContext(scope.Db);
            var sources = await BookingSources(orders, ct);

            foreach (var source in sources.Values)
            {
                repository.LockedRequest(source.Order.RequestId);
                repository.LockedLot(source.QuoteLine.LotId);
            }

            var allocations = await repository.ReadAllocationsAsync(
                sources.Keys.ToArray(), ct);

            if (allocations.Count != sources.Count)
            {
                throw MarketplaceAllocationRules.Conflict(
                    "allocation_conflict",
                    "Reserve every accepted source before fulfilling the request.");
            }

            foreach (var allocation in allocations)
            {
                repository.LockedLot(allocation.LotId);
                MarketplaceAllocationRules.RequireAllocation(
                    allocation, sources[allocation.OrderLineId]);

                if (allocation.State != "Reserved")
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "allocation_conflict",
                        "The source is no longer reserved for this request.");
                }
            }

            var requests = new List<BuyerRequest>();

            foreach (var order in sources.Values
                .Select(source => source.Order)
                .DistinctBy(order => order.Id))
            {
                var request = repository.LockedRequest(order.RequestId);
                MarketplaceAllocationRules.RequireCurrentRequest(request, order);

                if ((request.Status != "Open" && request.Status != "Fulfilled") ||
                    (request.Status == "Open" &&
                        (order.Plan.State != "Quoted" ||
                         order.Plan.Round != order.QuoteVersion.Round)))
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "request_unavailable",
                        "This request cannot be fulfilled.");
                }

                requests.Add(request);
            }

            foreach (var request in requests)
            {
                request.Status = "Fulfilled";
            }

            await repository.SaveChangesAsync(ct);
        }

        public async Task LockStockForReleaseAsync(
            SalesScope scope,
            IReadOnlyList<long> lineIds,
            CancellationToken ct)
        {
            repository.RequireContext(scope.Db);
            var ids = lineIds.ToArray();
            var orders = await repository.ReadOrdersForLinesAsync(ids, ct);
            var sources = MarketplaceAllocationRules.Sources(orders, ids);

            // Quote sources are immutable. Find lot keys before touching
            // allocation rows, preserving plan -> lots -> transport order.
            await repository.LockLotsAsync(
                sources.Values.Select(source => source.QuoteLine.LotId)
                    .Distinct().OrderBy(id => id).ToArray(),
                ct);
        }

        public async Task<long> ReleaseUnusedStockAsync(
            SalesScope scope,
            IReadOnlyList<long> unusedLineIds,
            CancellationToken ct)
        {
            repository.RequireContext(scope.Db);
            var ids = unusedLineIds.ToArray();

            if (ids.Length == 0)
            {
                return 0;
            }

            var orders = await repository.ReadOrdersForLinesAsync(ids, ct);
            var sources = MarketplaceAllocationRules.Sources(orders, ids);

            foreach (var source in sources.Values)
            {
                repository.LockedLot(source.QuoteLine.LotId);
            }

            var allocations = await repository.ReadAllocationsAsync(ids, ct);

            if (allocations.Count != ids.Length)
            {
                throw MarketplaceAllocationRules.Conflict(
                    "allocation_conflict",
                    "An order line has no stock allocation.");
            }

            // Physical milestones determine whether dispatch has happened.
            var logistics = scope.Port<ILogisticsOrderAllocation>();

            foreach (var order in orders)
            {
                var progress = await logistics.ShipmentProgressAsync(
                    scope, order.Id, ct);

                if (progress.OrderId != order.Id)
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "evidence_conflict",
                        "Shipment evidence belongs to another order.");
                }

                if (progress.Milestones.Any(milestone =>
                    order.Lines.Any(line => line.Id == milestone.OrderLineId) &&
                    milestone.Kind is "Dispatched" or "Received"))
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "already_dispatched",
                        "Dispatched produce cannot be restored by cancellation.");
                }
            }

            foreach (var allocation in allocations)
            {
                MarketplaceAllocationRules.RequireAllocation(
                    allocation, sources[allocation.OrderLineId]);

                if (allocation.State == "Collected")
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "custody_outstanding",
                        "Collected stock needs a verified physical return.");
                }

                if (allocation.State is not ("Reserved" or "Released" or "Returned"))
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "allocation_conflict",
                        "The allocation state is invalid.");
                }
            }

            var released = allocations
                .Where(allocation => allocation.State == "Reserved")
                .ToArray();

            var restored = MarketplaceAllocationRules.Total(
                released.Select(allocation => allocation.AllocatedG));

            var balances = released.GroupBy(allocation => allocation.LotId)
                .ToDictionary(
                    group => group.Key,
                    group => MarketplaceAllocationRules.RestoredBalance(
                        repository.LockedLot(group.Key),
                        MarketplaceAllocationRules.Total(
                            group.Select(allocation => allocation.AllocatedG))));

            foreach (var balance in balances)
            {
                // Withdrawn lots retain their publication state.
                repository.LockedLot(balance.Key).AvailableG = balance.Value;
            }

            var now = MarketplaceAllocationRules.Now();

            foreach (var allocation in released)
            {
                allocation.State = "Released";
                allocation.UpdatedAtUtc = now;
            }

            // Fulfilled requests retain their history after cancellation.
            await repository.SaveChangesAsync(ct);
            return restored;
        }

        private async Task<Dictionary<long, AllocationSource>> BookingSources(
            IReadOnlyList<BookedOrder> bookings,
            CancellationToken ct)
        {
            if (bookings.Count == 0 ||
                bookings.Any(order =>
                    order.OrderId <= 0 ||
                    order.RequestId <= 0 ||
                    order.BuyerId <= 0 ||
                    order.Lines.Count == 0) ||
                bookings.Select(order => order.OrderId).Distinct().Count() != bookings.Count ||
                bookings.Select(order => order.RequestId).Distinct().Count() != bookings.Count)
            {
                throw MarketplaceAllocationRules.Conflict(
                    "invalid_booking", "The booking is invalid.");
            }

            var orders = await repository.ReadOrdersAsync(
                bookings.Select(order => order.OrderId).ToArray(), ct);

            var sources = MarketplaceAllocationRules.Sources(
                orders,
                bookings.SelectMany(order => order.Lines)
                    .Select(line => line.OrderLineId).ToArray());

            // The whole plan's restored quantity must fit in one bigint.
            MarketplaceAllocationRules.Total(
                sources.Values.Select(source => source.QuoteLine.NetG));

            if (orders.Count != bookings.Count ||
                orders.Select(order => order.PlanId).Distinct().Count() != 1)
            {
                throw MarketplaceAllocationRules.Conflict(
                    "invalid_booking",
                    "All bookings must belong to the same existing plan.");
            }

            var byId = orders.ToDictionary(order => order.Id);

            foreach (var booking in bookings)
            {
                var order = byId[booking.OrderId];

                if (order.RequestId != booking.RequestId ||
                    order.BuyerId != booking.BuyerId ||
                    order.Lines.Count != booking.Lines.Count)
                {
                    throw MarketplaceAllocationRules.Conflict(
                        "invalid_booking",
                        "The booking differs from its accepted order.");
                }

                foreach (var line in booking.Lines)
                {
                    var source = sources[line.OrderLineId];

                    if (source.Order.Id != booking.OrderId ||
                        line.LotId != source.QuoteLine.LotId ||
                        line.NetG != source.QuoteLine.NetG ||
                        line.GrossG != source.QuoteLine.GrossG ||
                        line.Crates != source.QuoteLine.Crates ||
                        line.FreightShareBdt != source.QuoteLine.FreightShareBdt)
                    {
                        throw MarketplaceAllocationRules.Conflict(
                            "invalid_booking",
                            "The booking differs from the line's accepted source.");
                    }
                }
            }

            return sources;
        }
    }
}