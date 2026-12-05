using HarvestBridge.Api.Modules.Sales.Contracts;
using HarvestBridge.Api.Platform.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Modules.Sales.Orders;

public static class OrderHandoffRegistration
{
    public static IServiceCollection AddSalesHandoffs(this IServiceCollection services) => services
        .AddScoped<IOrderFulfilment, OrderHandoffs>()
        .AddScoped<IOrderAftercare, OrderHandoffs>();
}

// Sales controls the ordering, transaction and lifecycle. Each participant supplies only its own
// resource locks, guarded changes, or authorized projection.
internal sealed class OrderHandoffs : IOrderFulfilment, IOrderAftercare
{
    public async Task LockResourcesAsync(SalesScope scope, IReadOnlyList<long> requestIds,
        IReadOnlyList<long> lotIds, long tripId, long fareOfferId, IReadOnlyList<long> bayDayIds, CancellationToken ct)
    {
        RequireTransaction(scope);
        var market = scope.Port<IMarketplaceOrderAllocation>();
        var logistics = scope.Port<ILogisticsOrderAllocation>();
        await market.LockRequestsAndLotsAsync(scope, SortedKeys(requestIds), SortedKeys(lotIds), ct);
        await logistics.LockTripFareAndDaysAsync(scope, tripId, fareOfferId, SortedKeys(bayDayIds), ct);
    }

    public async Task BookAsync(SalesScope scope, long planId, long tripId, long fareOfferId,
        IReadOnlyList<BookedOrder> orders, CancellationToken ct)
    {
        RequireTransaction(scope);
        var market = scope.Port<IMarketplaceOrderAllocation>();
        var logistics = scope.Port<ILogisticsOrderAllocation>();
        await market.ReserveLotsAsync(scope, orders, ct);
        await logistics.ReserveTransportAsync(scope, planId, tripId, fareOfferId, orders, ct);
        await market.FulfilRequestsAsync(scope, orders, ct);
    }

    public async Task<ReleasedResources> ReleaseUnusedAsync(SalesScope scope, long planId,
        IReadOnlyList<long> lineIds, CancellationToken ct)
    {
        RequireTransaction(scope);
        var expected = await scope.Db.Set<SalesOrder>().Where(o => o.PlanId == planId)
            .SelectMany(o => o.Lines).Select(l => l.Id).OrderBy(id => id).ToArrayAsync(ct);
        if (expected.Length == 0 || !expected.SequenceEqual(lineIds.Order()))
            throw new InvalidOperationException("Cancellation must cover every line of the locked plan.");
        var market = scope.Port<IMarketplaceOrderAllocation>();
        var logistics = scope.Port<ILogisticsOrderAllocation>();
        await market.LockStockForReleaseAsync(scope, expected, ct);
        var result = await logistics.ReleaseUnusedTransportAsync(scope, planId, expected, ct);
        var classified = result.NewlyReleasedLineIds.Concat(result.OutstandingLineIds)
            .Concat(result.PreviouslyClosedLineIds).Order();
        if (!expected.SequenceEqual(classified) || result.TripGrossG < 0 || result.TripCrates < 0 ||
            result.FreightBdt < 0 || result.BayDayGrossG < 0 || result.BayDayCrates < 0)
            throw new InvalidOperationException("Logistics returned an inconsistent custody disposition.");
        var restored = await market.ReleaseUnusedStockAsync(scope, SortedKeys(result.NewlyReleasedLineIds), ct);
        if (restored < 0) throw new InvalidOperationException("Marketplace returned a negative stock release.");
        return new ReleasedResources(restored, result.TripGrossG, result.TripCrates, result.FreightBdt,
            result.BayDayGrossG, result.BayDayCrates, SortedKeys(result.OutstandingLineIds));
    }

    public Task RecordCancellationAsync(SalesScope scope, long orderId, CurrentActor actor, string reason,
        CancellationToken ct)
    {
        RequireTransaction(scope);
        return scope.Port<ISettlementOrders>().RecordCancellationAsync(scope, orderId, actor, reason, ct);
    }

    public async Task<OrderProgress> ReadProgressAsync(SalesScope scope, long orderId, CancellationToken ct)
    {
        var shipment = await scope.Port<ILogisticsOrderAllocation>().ShipmentProgressAsync(scope, orderId, ct);
        var settlement = await scope.Port<ISettlementOrders>().SettlementProgressAsync(scope, orderId, ct);
        if (shipment.OrderId != orderId || settlement.OrderId != orderId)
            throw new InvalidOperationException("An order projection returned an unrelated record.");
        return new OrderProgress(shipment.Milestones, settlement.ReceiptIssued, settlement.HasOpenIssue,
            shipment.HasOutstandingCustody, settlement.AdvancesPaidBdt, settlement.BalanceDueBdt, settlement.RefundableCreditBdt);
    }

    private static long[] SortedKeys(IEnumerable<long> ids) => ids.Distinct().Order().ToArray();

    private static void RequireTransaction(SalesScope scope)
    {
        if (scope.Db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Order handoffs require the caller's open transaction.");
    }
}
