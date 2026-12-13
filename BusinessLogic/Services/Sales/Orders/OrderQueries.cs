using HarvestBridge.DAL.Model;

namespace HarvestBridge.BLL.Services.Sales.Orders;

internal static class OrderQueries
{
    private static void RequireOrderReader(CurrentActor actor)
    {
        if (actor.Role is not (ParticipantRoles.Buyer or ParticipantRoles.Coordinator))
            throw new SalesError(403, "forbidden", "Access denied.");
    }

    internal static async Task<object> ListAsync(SalesScope scope, CurrentActor actor, string? cursor, CancellationToken ct)
    {
        const int limit = 50;
        var from = SalesHttp.ParseCursor(cursor);
        RequireOrderReader(actor);
        var rows = await scope.Repository.ListOrdersAsync(actor, from, limit + 1, ct);
        var items = rows.Take(limit).ToArray();
        return new { Items = items, NextCursor = rows.Count > limit ? SalesHttp.MakeCursor(items[^1].OrderId) : null };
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

    internal static async Task<object> DetailAsync(SalesScope scope, CurrentActor actor, long id, CancellationToken ct)
    {
        var order = await LoadVisible(scope, actor, id, ct);
        var progress = await scope.Port<IOrderAftercare>().ReadProgressAsync(scope, order.Id, ct);
        var quote = order.QuoteVersion;
        return new
        {
            OrderId = order.Id, order.PlanId, order.RequestId, order.BuyerId, order.QuoteVersionId,
            order.Plan.State, order.ConfirmedAtUtc, quote.Round, quote.TripId, quote.FareOfferId, quote.Destination,
            quote.DeliveryStartUtc, quote.DeliveryEndUtc, quote.TripDestination,
            quote.PickupFromUtc, quote.PickupToUtc, quote.DeliverFromUtc, quote.DeliverToUtc,
            Lines = order.Lines.OrderBy(l => l.Id).Select(item =>
            {
                var l = item.QuoteLine;
                return new { OrderLineId = item.Id, item.QuoteLineId, l.LotId, l.FarmerId, l.FarmLabel,
                    l.CropId, l.GradeId, l.PickupPoint, l.PickupStartUtc, l.PickupEndUtc, l.PackingDetails,
                    l.NetG, l.GrossG, l.Crates, l.TermCode, l.ProduceAdvancePct, l.PricePerKgBdt,
                    l.ProduceValueBdt, l.FreightShareBdt, l.StorageFeeBdt, l.AdvanceDueBdt,
                    StorageDays = l.StorageDays.OrderBy(d => d.Date).Select(d => new { d.BayDayId, d.BayId, d.Date,
                        d.ProfileId, d.ProfileRevision, d.GrossG, d.Crates, d.FeeBdt }) };
            }),
            Settlement = new { progress.ReceiptIssued, progress.AdvancesPaidBdt, progress.BalanceDueBdt, progress.RefundableCreditBdt },
            Milestones = VisibleMilestones(order, progress)
        };
    }

    internal static async Task<object> MilestonesAsync(SalesScope scope, CurrentActor actor, long id, CancellationToken ct)
    {
        var order = await LoadVisible(scope, actor, id, ct);
        var progress = await scope.Port<IOrderAftercare>().ReadProgressAsync(scope, order.Id, ct);
        return new { OrderId = order.Id, Items = VisibleMilestones(order, progress) };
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
