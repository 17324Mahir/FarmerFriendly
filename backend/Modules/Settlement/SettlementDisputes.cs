using HarvestBridge.Api.Modules.Sales;
using HarvestBridge.Api.Modules.Sales.Contracts;
using HarvestBridge.Api.Modules.Sales.Orders;
using HarvestBridge.Api.Platform.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Modules.Settlement;

internal static class SettlementDisputes
{
    private static IQueryable<Dispute> ForOrder(SalesScope scope, long orderId) =>
        scope.Db.Set<Dispute>().Where(d => d.ReceiptLine!.OrderId == orderId);

    internal static async Task<object> ListAsync(SalesScope scope, long orderId, string? cursor, CancellationToken ct)
    {
        const int limit = 50;
        var from = SalesHttp.ParseCursor(cursor);
        var rows = await ForOrder(scope, orderId).AsNoTracking().Where(d => d.Id > from).OrderBy(d => d.Id)
            .Take(limit + 1).ToListAsync(ct);
        return new { Items = rows.Take(limit).Select(View).ToArray(),
            NextCursor = rows.Count > limit ? SalesHttp.MakeCursor(rows[limit - 1].Id) : null };
    }

    internal static async Task<SalesResult> OpenAsync(SalesScope scope, SettlementOrder order, CurrentActor actor,
        OpenDispute command, CancellationToken ct)
    {
        if (!await scope.Db.Set<ReceiptLine>().AnyAsync(
            line => line.ReceiptId == command.ReceiptId && line.OrderLineId == command.OrderLineId &&
                line.OrderId == order.OrderId, ct))
            throw new SalesError(404, "not_found", "Receipt line not found on this order.");
        if (await ForOrder(scope, order.OrderId).AnyAsync(d => d.ReceiptId == command.ReceiptId &&
            d.OrderLineId == command.OrderLineId && d.Status == "Open", ct))
            throw new SalesError(409, "dispute_already_open", "This line already has an open dispute.");

        var entry = new Dispute
        {
            ReceiptId = command.ReceiptId,
            OrderLineId = command.OrderLineId,
            OpenedBy = actor.UserId,
            OpenedAtUtc = DateTime.UtcNow,
            Reason = command.Reason
        };
        scope.Db.Add(entry);
        await scope.Db.SaveChangesAsync(ct);
        return new SalesResult(201, View(entry), entry.Version);
    }

    internal static async Task<SalesResult> ResolveAsync(SalesScope scope, SettlementOrder order, CurrentActor actor,
        long disputeId, ResolveDispute command, HttpRequest request, CancellationToken ct)
    {
        var entry = await ForOrder(scope, order.OrderId).SingleOrDefaultAsync(d => d.Id == disputeId, ct)
            ?? throw new SalesError(404, "not_found", "Dispute not found on this order.");
        SalesHttp.RequireVersion(request, entry.Version);
        if (entry.Status != "Open")
            throw new SalesError(409, "dispute_resolved", "This dispute already has a decision.");
        entry.Status = "Resolved";
        entry.Resolution = command.Decision;
        entry.ResolvedBy = actor.UserId;
        entry.ResolvedAtUtc = DateTime.UtcNow;
        await scope.Db.SaveChangesAsync(ct);
        if (order.PlanState == "Confirmed")
            await OrderLifecycle.UpdateFromEvidenceAsync(scope, order.PlanId, actor, ct);
        return new SalesResult(200, View(entry), entry.Version);
    }

    private static object View(Dispute entry) => new { DisputeId = entry.Id, entry.ReceiptId, entry.OrderLineId,
        entry.OpenedAtUtc, entry.Reason, entry.Status, Decision = entry.Resolution,
        entry.ResolvedAtUtc, Etag = SalesHttp.Tag(entry.Version) };
}
