using HarvestBridge.Api.Modules.Sales.Planning;
using HarvestBridge.Api.Platform.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Modules.Sales.Orders;

internal static class Confirmation
{
    // The caller has locked the assigned plan and checked its ETag inside the command transaction.
    internal static async Task<SalesResult> ConfirmAsync(SalesScope scope, SalesPlan plan, int round,
        CurrentActor actor, CancellationToken ct)
    {
        if (plan.State != "Quoted" || round != plan.Round)
            throw Superseded();

        var members = await scope.Db.Set<PlanRequest>().Where(m => m.PlanId == plan.Id && m.IsActive)
            .OrderBy(m => m.RequestId).ToListAsync(ct);
        var quotes = await scope.Db.Set<QuoteVersion>()
            .Where(q => q.PlanRequest.PlanId == plan.Id && q.PlanRequest.IsActive && q.Round == round)
            .Include(q => q.PlanRequest).Include(q => q.Acceptance)
            .Include(q => q.Lines).ThenInclude(l => l.StorageDays)
            .OrderBy(q => q.PlanRequest.RequestId).AsSplitQuery().ToListAsync(ct);
        if (members.Count == 0 || members.Count != quotes.Count ||
            quotes.Any(q => q.TripId != plan.TripId || q.FareOfferId != quotes[0].FareOfferId || q.Lines.Count == 0))
            throw Superseded();
        if (quotes.Any(q => q.Acceptance?.AcceptedBy != q.BuyerId))
            throw new SalesError(409, "acceptance_required", "Every buyer must accept their current quote.");

        var fulfilment = scope.Port<IOrderFulfilment>();
        var lines = quotes.SelectMany(q => q.Lines).ToArray();
        var fareId = quotes[0].FareOfferId;
        await fulfilment.LockResourcesAsync(scope, members.Select(m => m.RequestId).ToArray(),
            lines.Select(l => l.LotId).Distinct().Order().ToArray(), plan.TripId, fareId,
            lines.SelectMany(l => l.StorageDays).Select(d => d.BayDayId).Distinct().Order().ToArray(), ct);

        await CheckRequests(scope, plan, quotes, ct);
        var lots = await CheckLots(scope, plan, lines, ct);
        await CheckTripAndFare(scope, plan, quotes, lines, ct);
        await CheckBayDays(scope, plan, lines, lots, ct);

        var now = DateTime.UtcNow;
        var orders = new List<SalesOrder>();
        foreach (var quote in quotes)
        {
            var order = new SalesOrder
            {
                PlanId = plan.Id, PlanRequestId = quote.PlanRequestId, RequestId = quote.PlanRequest.RequestId,
                QuoteVersionId = quote.Id, BuyerId = quote.BuyerId, ConfirmedAtUtc = now
            };
            foreach (var source in quote.Lines.OrderBy(l => l.Id))
                order.Lines.Add(new OrderLine { QuoteVersionId = quote.Id, QuoteLineId = source.Id, QuoteLine = source });
            orders.Add(order);
        }
        scope.Db.AddRange(orders);
        await scope.Db.SaveChangesAsync(ct);
        var bookings = orders.Select(order => new BookedOrder(order.Id, order.RequestId, order.BuyerId,
            order.Lines.Select(line => new BookedSource(line.Id, line.QuoteLine.LotId, line.QuoteLine.NetG,
                line.QuoteLine.GrossG, line.QuoteLine.Crates, line.QuoteLine.FreightShareBdt,
                line.QuoteLine.StorageDays.Select(day => new BookedDay(day.BayDayId, day.GrossG, day.Crates)).ToArray()))
                .ToArray())).ToArray();
        await fulfilment.BookAsync(scope, plan.Id, plan.TripId, fareId, bookings, ct);

        plan.State = "Confirmed";
        plan.ConfirmedAtUtc = now;
        scope.Db.Add(new PlanEvent { PlanId = plan.Id, ActorId = actor.UserId, Kind = "Confirmed", AtUtc = now });
        await scope.Db.SaveChangesAsync(ct);
        return new SalesResult(201, new
        {
            PlanId = plan.Id, Round = round,
            Orders = bookings.Select(o => new { o.RequestId, o.OrderId }).ToArray()
        }, plan.Version);
    }

    private static async Task CheckRequests(SalesScope scope, SalesPlan plan, List<QuoteVersion> quotes,
        CancellationToken ct)
    {
        var market = scope.Port<ISalesMarketplace>();
        foreach (var quote in quotes)
        {
            var request = await market.RequestAsync(scope, quote.PlanRequest.RequestId, ct);
            if (request is null || request.CooperativeId != plan.CooperativeId || request.Status != "Open" ||
                request.AssignedCoordinatorId != plan.CoordinatorId || request.Revision != quote.RequestRevision ||
                request.BuyerId != quote.BuyerId || request.Destination != quote.Destination ||
                request.DeliveryStartUtc != quote.DeliveryStartUtc || request.DeliveryEndUtc != quote.DeliveryEndUtc ||
                request.RequestedG != quote.Lines.Sum(l => (decimal)l.NetG) ||
                quote.Lines.Any(l => l.CropId != request.CropId || l.GradeId != request.GradeId))
                throw Superseded();
        }
    }

    private static async Task<Dictionary<long, LotFacts>> CheckLots(SalesScope scope, SalesPlan plan,
        QuoteLine[] lines, CancellationToken ct)
    {
        var market = scope.Port<ISalesMarketplace>();
        var lots = new Dictionary<long, LotFacts>();
        foreach (var group in lines.GroupBy(l => l.LotId).OrderBy(g => g.Key))
        {
            var lot = await market.LotAsync(scope, group.Key, ct);
            if (lot is null || lot.CooperativeId != plan.CooperativeId || lot.PublicationState != "Published" ||
                group.Any(l => l.OfferRevision != lot.OfferRevision || l.FarmerId != lot.FarmerId ||
                    l.CropId != lot.CropId || l.GradeId != lot.GradeId || l.PricePerKgBdt != lot.PricePerKgBdt ||
                    l.TermCode != lot.TermCode || l.ProduceAdvancePct != lot.ProduceAdvancePct ||
                    l.PickupStartUtc != lot.PickupStartUtc || l.PickupEndUtc != lot.PickupEndUtc ||
                    l.PickupPoint != lot.PickupPoint))
                throw Superseded();
            if (group.Sum(l => (decimal)l.NetG) > lot.AvailableG)
                throw new SalesError(409, "stock_unavailable", "The lot has insufficient available stock.");
            lots.Add(group.Key, lot);
        }
        return lots;
    }

    private static async Task CheckTripAndFare(SalesScope scope, SalesPlan plan, List<QuoteVersion> quotes,
        QuoteLine[] lines, CancellationToken ct)
    {
        var logistics = scope.Port<ISalesLogistics>();
        var trip = await logistics.TripAsync(scope, plan.TripId, ct);
        var fare = await logistics.LatestFareAsync(scope, plan.Id, plan.TripId, ct);
        var freight = lines.Sum(l => l.FreightShareBdt);
        if (trip is null || trip.CooperativeId != plan.CooperativeId || trip.CoordinatorId != plan.CoordinatorId ||
            trip.Status != "Open" || fare is null || fare.TripId != plan.TripId || fare.PlanId != plan.Id ||
            fare.Id != quotes[0].FareOfferId || fare.AmountBdt != freight ||
            quotes.Any(q => q.TripDestination != trip.Destination ||
                q.PickupFromUtc != trip.PickupFromUtc || q.PickupToUtc != trip.PickupToUtc ||
                q.DeliverFromUtc != trip.DeliverFromUtc || q.DeliverToUtc != trip.DeliverToUtc))
            throw Superseded();
        if (lines.Sum(l => (decimal)l.GrossG) > trip.FreeGrossG || lines.Sum(l => (long)l.Crates) > trip.FreeCrates ||
            freight > trip.RemainingFareBdt)
            throw new SalesError(409, "trip_capacity", "The trip has insufficient capacity or fare budget.");
    }

    private static async Task CheckBayDays(SalesScope scope, SalesPlan plan, QuoteLine[] lines,
        IReadOnlyDictionary<long, LotFacts> lots, CancellationToken ct)
    {
        var logistics = scope.Port<ISalesLogistics>();
        var booked = lines.SelectMany(l => l.StorageDays.Select(day => (day, l.LotId)));
        foreach (var group in booked.GroupBy(item => item.day.BayDayId).OrderBy(g => g.Key))
        {
            var gross = group.Sum(item => (decimal)item.day.GrossG);
            var crates = group.Sum(item => (long)item.day.Crates);
            foreach (var (day, lotId) in group)
            {
                var current = await logistics.BayDayAsync(scope, day.BayDayId, lots[lotId], ct);
                if (current is null || gross > current.FreeGrossG || crates > current.FreeCrates)
                    throw new SalesError(409, "storage_capacity", "A required storage day is unavailable.");
                if (!current.Eligible || current.CooperativeId != plan.CooperativeId || current.BayId != day.BayId ||
                    current.LocalDate != day.Date || current.ProfileId != day.ProfileId ||
                    current.ProfileVersion != day.ProfileRevision)
                    throw Superseded();
            }
        }
    }

    private static SalesError Superseded() =>
        new(409, "quote_superseded", "The accepted terms are no longer current. Issue a new quote round.");
}
