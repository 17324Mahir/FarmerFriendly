using HarvestBridge.Api.Platform.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Modules.Sales.Orders;

internal static class OrderQueries
{
    private static IQueryable<SalesOrder> Visible(SalesScope scope, CurrentActor actor)
    {
        var query = scope.Db.Set<SalesOrder>().AsNoTracking().Where(o => o.Plan.CooperativeId == actor.CooperativeId);
        return actor.Role switch
        {
            ParticipantRoles.Buyer => query.Where(o => o.BuyerId == actor.UserId),
            ParticipantRoles.Coordinator => query.Where(o => o.Plan.CoordinatorId == actor.UserId),
            _ => throw new SalesError(403, "forbidden", "Access denied.")
        };
    }

    internal static async Task<object> ListAsync(SalesScope scope, CurrentActor actor, string? cursor, CancellationToken ct)
    {
        const int limit = 50;
        var from = SalesHttp.ParseCursor(cursor);
        var rows = await Visible(scope, actor).Where(o => o.Id > from).OrderBy(o => o.Id)
            .Select(o => new { OrderId = o.Id, o.PlanId, o.RequestId, o.BuyerId, o.QuoteVersionId,
                o.ConfirmedAtUtc, o.Plan.State }).Take(limit + 1).ToListAsync(ct);
        var items = rows.Take(limit).ToArray();
        return new { Items = items, NextCursor = rows.Count > limit ? SalesHttp.MakeCursor(items[^1].OrderId) : null };
    }

    private static async Task<SalesOrder> LoadVisible(SalesScope scope, CurrentActor actor, long id, CancellationToken ct)
    {
        var order = await Visible(scope, actor).Where(o => o.Id == id).Include(o => o.Plan)
            .Include(o => o.QuoteVersion).Include(o => o.Lines).ThenInclude(l => l.QuoteLine)
            .ThenInclude(l => l.StorageDays).AsSplitQuery().SingleOrDefaultAsync(ct);
        if (order is not null) return order;
        if (await scope.Db.Set<SalesOrder>().AnyAsync(o => o.Id == id, ct))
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
