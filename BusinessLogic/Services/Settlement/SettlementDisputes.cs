using HarvestBridge.BLL.DTOs.Settlement;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Settlement;

internal static class SettlementDisputes
{
    internal static async Task<object> ListAsync(SettlementRepository repository, long orderId, string? cursor,
        CancellationToken ct)
    {
        const int limit = 50;
        var from = SalesHttp.ParseCursor(cursor);
        var rows = await repository.ListDisputesAsync(orderId, from, limit + 1, ct);
        return new { Items = rows.Take(limit).Select(View).ToArray(),
            NextCursor = rows.Count > limit ? SalesHttp.MakeCursor(rows[limit - 1].Id) : null };
    }

    internal static async Task<SalesResult> OpenAsync(SettlementRepository repository, SettlementOrder order,
        CurrentActor actor, OpenDispute command, CancellationToken ct)
    {
        if (!await repository.HasReceiptLineAsync(order.OrderId, command.ReceiptId, command.OrderLineId, ct))
            throw new SalesError(404, "not_found", "Receipt line not found on this order.");
        if (await repository.HasOpenLineDisputeAsync(order.OrderId, command.ReceiptId, command.OrderLineId, ct))
            throw new SalesError(409, "dispute_already_open", "This line already has an open dispute.");

        var entry = new Dispute
        {
            ReceiptId = command.ReceiptId,
            OrderLineId = command.OrderLineId,
            OpenedBy = actor.UserId,
            OpenedAtUtc = DateTime.UtcNow,
            Reason = command.Reason
        };
        repository.AddDispute(entry);
        await repository.SaveChangesAsync(ct);
        return new SalesResult(201, View(entry), entry.Version);
    }

    internal static async Task<SalesResult> ResolveAsync(SalesScope scope, SettlementRepository repository,
        SettlementOrder order, CurrentActor actor, long disputeId, ResolveDispute command,
        IReadOnlyList<string?> versions, CancellationToken ct)
    {
        var entry = await repository.FindDisputeAsync(order.OrderId, disputeId, ct)
            ?? throw new SalesError(404, "not_found", "Dispute not found on this order.");
        SalesHttp.RequireVersion(versions, entry.Version);
        if (entry.Status != "Open")
            throw new SalesError(409, "dispute_resolved", "This dispute already has a decision.");
        entry.Status = "Resolved";
        entry.Resolution = command.Decision;
        entry.ResolvedBy = actor.UserId;
        entry.ResolvedAtUtc = DateTime.UtcNow;
        await repository.SaveChangesAsync(ct);
        if (order.PlanState == "Confirmed")
            await OrderLifecycle.UpdateFromEvidenceAsync(scope, order.PlanId, actor, ct);
        return new SalesResult(200, View(entry), entry.Version);
    }

    private static object View(Dispute entry) => new { DisputeId = entry.Id, entry.ReceiptId, entry.OrderLineId,
        entry.OpenedAtUtc, entry.Reason, entry.Status, Decision = entry.Resolution,
        entry.ResolvedAtUtc, Etag = SalesHttp.Tag(entry.Version) };
}
