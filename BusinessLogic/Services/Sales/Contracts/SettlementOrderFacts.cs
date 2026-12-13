using HarvestBridge.DAL.Model;

namespace HarvestBridge.BLL.Services.Sales.Contracts;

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
        await scope.Repository.FindOrderPlanAsync(orderId, ct)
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
        var order = await scope.Repository.ReadSettlementHeaderAsync(orderId, planId, ct)
            ?? throw new SalesError(404, "not_found", "Order not found.");

        if (actor.CooperativeId != order.CooperativeId ||
            !(actor.Role == ParticipantRoles.Buyer && actor.UserId == order.BuyerId ||
              actor.Role == ParticipantRoles.Coordinator && actor.UserId == order.CoordinatorId))
            throw new SalesError(403, "forbidden", "Access denied.");

        var storedLines = await scope.Repository.ReadSettlementLinesAsync(orderId, planId, ct);
        var lines = storedLines.Select(l => new SettlementLine(l.OrderLineId, l.LotId, l.FarmerId, l.BookedNetG,
            l.TermCode, l.PricePerKgBdt, l.RequiredAdvanceBdt, l.FreightShareBdt, l.StorageFeeBdt, l.FarmLabel)).ToArray();
        return new SettlementOrder(orderId, order.PlanId, order.State, order.CooperativeId, order.BuyerId,
            order.CoordinatorId, order.ConfirmedAtUtc, lines);
    }
}
