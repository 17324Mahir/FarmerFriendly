using HarvestBridge.BLL.DTOs.Sales;
using HarvestBridge.BLL.Mappers;
using HarvestBridge.DAL.Model;

namespace HarvestBridge.BLL.Services.Sales.Orders;

internal static class OrderQueries
{
    private static void RequireOrderReader(CurrentActor actor)
    {
        if (actor.Role is not (ParticipantRoles.Buyer or ParticipantRoles.Coordinator))
            throw new SalesError(403, "forbidden", "Access denied.");
    }

    internal static async Task<OrdersPageResponse> ListAsync(SalesScope scope, CurrentActor actor, string? cursor, CancellationToken ct)
    {
        const int limit = 50;
        var from = SalesHttp.ParseCursor(cursor);
        RequireOrderReader(actor);
        var rows = await scope.Repository.ListOrdersAsync(actor, from, limit + 1, ct);
        var items = rows.Take(limit).ToArray();
        return SalesMapper.ToOrdersPage(items,
            rows.Count > limit ? SalesHttp.MakeCursor(items[^1].OrderId) : null);
    }

    private static async Task<SalesOrder> LoadVisible(SalesScope scope, CurrentActor actor, long id, CancellationToken ct)
    {
        RequireOrderReader(actor);
        var order = await scope.Repository.FindVisibleOrderAsync(actor, id, ct);
        if (order is not null) return order;
        if (await scope.Repository.HasOrderAsync(id, ct))
            throw new SalesError(403, "forbidden", "Access denied.");
        throw new SalesError(404, "not_found", "Order not found.");
    }

    internal static async Task<OrderDetailsResponse> DetailAsync(SalesScope scope, CurrentActor actor, long id, CancellationToken ct)
    {
        var order = await LoadVisible(scope, actor, id, ct);
        var progress = await scope.Port<IOrderAftercare>().ReadProgressAsync(scope, order.Id, ct);
        return SalesMapper.ToOrderDetails(order, progress, VisibleMilestones(order, progress));
    }

    internal static async Task<OrderMilestonesResponse> MilestonesAsync(SalesScope scope, CurrentActor actor, long id, CancellationToken ct)
    {
        var order = await LoadVisible(scope, actor, id, ct);
        var progress = await scope.Port<IOrderAftercare>().ReadProgressAsync(scope, order.Id, ct);
        return SalesMapper.ToOrderMilestones(order.Id, VisibleMilestones(order, progress));
    }

    private static OrderMilestone[] VisibleMilestones(SalesOrder order, OrderProgress progress)
    {
        var storageByLine = order.Lines.ToDictionary(l => l.Id, l => l.QuoteLine.StorageDays.Count > 0);
        var handling = progress.Milestones.Where(m => storageByLine.TryGetValue(m.OrderLineId, out var bookedStorage)
            && OrderLifecycle.IsPhysicalMilestone(m.Kind)
            && (bookedStorage || m.Kind is not ("InStorage" or "StorageReleased")));
        return order.Lines.Select(l => new OrderMilestone(l.Id, "Confirmed", order.ConfirmedAtUtc))
            .Concat(handling).OrderBy(m => m.AtUtc).ThenBy(m => m.OrderLineId).ThenBy(m => m.Kind, StringComparer.Ordinal).ToArray();
    }
}
