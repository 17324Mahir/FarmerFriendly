using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed class LogisticsMarketplaceEvidence : IMarketplaceCustodyEvidence
{
    public async Task<MarketplaceCustodyFacts?> ReadAsync(
        SalesScope scope, long orderLineId, CancellationToken ct)
    {
        var source = await (
            from line in scope.Db.Set<OrderLine>().AsNoTracking()
            join order in scope.Db.Set<SalesOrder>() on line.OrderId equals order.Id
            join quote in scope.Db.Set<QuoteLine>() on line.QuoteLineId equals quote.Id
            where line.Id == orderLineId
            select new
            {
                order.PlanId,
                OrderId = order.Id,
                quote.LotId,
                quote.NetG
            })
            .SingleOrDefaultAsync(ct);

        if (source is null) return null;

        var kinds = await scope.Db.HandlingEvents.AsNoTracking()
            .Where(e => e.OrderLineId == orderLineId)
            .Select(e => e.Kind)
            .ToArrayAsync(ct);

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