using HarvestBridge.Api.Platform.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Modules.Sales.Contracts;

public sealed record SettlementLine(long OrderLineId, long LotId, int FarmerId, long BookedNetG, string TermCode,
    decimal PricePerKgBdt, decimal RequiredAdvanceBdt, decimal FreightShareBdt, decimal StorageFeeBdt,
    string FarmLabel = "");
public sealed record SettlementOrder(long OrderId, long PlanId, string PlanState, int CooperativeId,
    int BuyerId, int CoordinatorId, DateTime ConfirmedAtUtc, IReadOnlyList<SettlementLine> Lines);

// Used from a verified buyer/coordinator payment, receipt or dispute command. The caller locates the
// candidate plan first, then opens its unit of work and validates both IDs under the plan lock here.
public static class SettlementOrderFacts
{
    public static async Task<long> FindPlanAsync(SalesScope scope, long orderId, CancellationToken ct) =>
        await scope.Db.Set<SalesOrder>().Where(o => o.Id == orderId)
            .Select(o => (long?)o.PlanId).SingleOrDefaultAsync(ct)
        ?? throw new SalesError(404, "not_found", "Order not found.");

    public static async Task<SettlementOrder> LoadAsync(SalesScope scope, CurrentActor actor, long planId,
        long orderId, CancellationToken ct)
    {
        var plan = await scope.LockPlan(planId, ct);
        return await ReadAsync(scope, actor, orderId, ct, plan.Id);
    }

    public static Task<SettlementOrder> ReadAsync(SalesScope scope, CurrentActor actor, long orderId,
        CancellationToken ct) => ReadAsync(scope, actor, orderId, ct, planId: null);

    private static async Task<SettlementOrder> ReadAsync(SalesScope scope, CurrentActor actor, long orderId,
        CancellationToken ct, long? planId)
    {
        var dbOrders = scope.Db.Set<SalesOrder>().Where(o => o.Id == orderId);
        if (planId.HasValue) dbOrders = dbOrders.Where(o => o.PlanId == planId.Value);

        var order = await dbOrders.Select(o => new {
            o.PlanId, o.Plan.State, o.Plan.CooperativeId, o.Plan.CoordinatorId, o.BuyerId, o.ConfirmedAtUtc
        }).SingleOrDefaultAsync(ct)
            ?? throw new SalesError(404, "not_found", "Order not found.");

        if (actor.CooperativeId != order.CooperativeId ||
            !(actor.Role == ParticipantRoles.Buyer && actor.UserId == order.BuyerId ||
              actor.Role == ParticipantRoles.Coordinator && actor.UserId == order.CoordinatorId))
            throw new SalesError(403, "forbidden", "Access denied.");

        var lines = await dbOrders.SelectMany(o => o.Lines).OrderBy(l => l.Id)
            .Select(l => new SettlementLine(l.Id, l.QuoteLine.LotId, l.QuoteLine.FarmerId, l.QuoteLine.NetG,
                l.QuoteLine.TermCode, l.QuoteLine.PricePerKgBdt, l.QuoteLine.AdvanceDueBdt,
                l.QuoteLine.FreightShareBdt, l.QuoteLine.StorageFeeBdt, l.QuoteLine.FarmLabel)).ToListAsync(ct);
        return new SettlementOrder(orderId, order.PlanId, order.State, order.CooperativeId, order.BuyerId,
            order.CoordinatorId, order.ConfirmedAtUtc, lines);
    }
}
