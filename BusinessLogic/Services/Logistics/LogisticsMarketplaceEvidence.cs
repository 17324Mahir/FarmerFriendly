using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed class LogisticsMarketplaceEvidence(LogisticsRepository repository) : IMarketplaceCustodyEvidence
{
    public async Task<MarketplaceCustodyFacts?> ReadAsync(
        SalesScope scope, long orderLineId, CancellationToken ct)
    {
        repository.RequireContext(scope.Db);
        var source = await repository.FindCustodySourceAsync(orderLineId, ct);
        if (source is null) return null;

        var kinds = await repository.ListEventKindsAsync(orderLineId, ct);

        if (!kinds.Contains("Collected") &&
            !kinds.Contains("Returned") &&
            !kinds.Contains("Dispatched"))
            return null;

        return new MarketplaceCustodyFacts
        {
            PlanId = source.PlanId,
            OrderId = source.OrderId,
            OrderLineId = orderLineId,
            LotId = source.LotId,
            CollectedG = kinds.Contains("Collected") ? source.NetG : 0,
            ReturnedG = kinds.Contains("Returned") ? source.NetG : 0,
            HasDispatched = kinds.Contains("Dispatched") || kinds.Contains("Received")
        };
    }
}
