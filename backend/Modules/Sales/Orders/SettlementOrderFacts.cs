using HarvestBridge.Api.Platform.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Modules.Sales.Contracts;

public sealed record SettlementLine(long OrderLineId, long LotId, int FarmerId, long BookedNetG, string TermCode,
    decimal PricePerKgBdt, decimal RequiredAdvanceBdt, decimal FreightShareBdt, decimal StorageFeeBdt);
public sealed record SettlementOrder(long OrderId, long PlanId, string PlanState, int CooperativeId,
    int BuyerId, int CoordinatorId, DateTime ConfirmedAtUtc, IReadOnlyList<SettlementLine> Lines);

// Used from a verified buyer/coordinator payment, receipt or dispute command. The caller locates the
// candidate plan first, then opens its unit of work and validates both IDs under the plan lock here.
public static class SettlementOrderFacts
{
    public static async Task<SettlementOrder> LoadAsync(SalesScope scope, CurrentActor actor, long planId,
        long orderId, CancellationToken ct)
    {
        var plan = await scope.LockPlan(planId, ct);
        if (actor.CooperativeId != plan.CooperativeId ||
            !(actor.Role == ParticipantRoles.Buyer ||
              actor.Role == ParticipantRoles.Coordinator && actor.UserId == plan.CoordinatorId))
            throw new SalesError(403, "forbidden", "Access denied.");

        var dbOrders = scope.Db.Set<SalesOrder>().Where(o => o.PlanId == plan.Id && o.Id == orderId);
        var order = await dbOrders.Select(o => new { o.BuyerId, o.ConfirmedAtUtc }).SingleOrDefaultAsync(ct)
            ?? throw new SalesError(404, "not_found", "Order not found.");
        if (actor.Role == ParticipantRoles.Buyer && actor.UserId != order.BuyerId)
            throw new SalesError(403, "forbidden", "Access denied.");

        var lines = await dbOrders.SelectMany(o => o.Lines).OrderBy(l => l.Id)
            .Select(l => new SettlementLine(l.Id, l.QuoteLine.LotId, l.QuoteLine.FarmerId, l.QuoteLine.NetG,
                l.QuoteLine.TermCode, l.QuoteLine.PricePerKgBdt, l.QuoteLine.AdvanceDueBdt,
                l.QuoteLine.FreightShareBdt, l.QuoteLine.StorageFeeBdt)).ToListAsync(ct);
        return new SettlementOrder(orderId, plan.Id, plan.State, plan.CooperativeId, order.BuyerId,
            plan.CoordinatorId, order.ConfirmedAtUtc, lines);
    }
}
