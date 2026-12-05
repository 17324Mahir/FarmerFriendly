using HarvestBridge.Api.Platform.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Modules.Sales.Planning;

internal static class QuoteAccess
{
    internal static async Task<(QuoteVersion Quote, RequestFacts Request)> Load(SalesScope scope, long quoteId,
        long? parent, CurrentActor actor, bool forWrite, CancellationToken ct)
    {
        var set = scope.Db.Set<QuoteVersion>();
        if (forWrite)
        {
            // Scope-by-id routing uses an immutable quote->membership->plan link.
            var planId = await set.Where(q => q.Id == quoteId).Select(q => (long?)q.PlanRequest.PlanId)
                .SingleOrDefaultAsync(ct) ?? throw PlanAccess.Missing();
            await scope.LockPlan(planId, ct);
        }
        var quote = await set.Include(q => q.PlanRequest).ThenInclude(m => m.Plan)
            .Include(q => q.Acceptance).SingleOrDefaultAsync(q => q.Id == quoteId, ct) ?? throw PlanAccess.Missing();
        var member = quote.PlanRequest;
        if (parent.HasValue && parent != member.RequestId) throw PlanAccess.Missing();
        if (member.Plan.CooperativeId != actor.CooperativeId ||
            (actor.Role == ParticipantRoles.Buyer && quote.BuyerId != actor.UserId) ||
            (actor.Role == ParticipantRoles.Coordinator && member.Plan.CoordinatorId != actor.UserId))
            throw PlanAccess.Forbidden();
        var request = await PlanAccess.Request(scope, member.RequestId, actor, ct);
        AuthorizeRequest(request, actor);
        return (quote, request);
    }

    internal static void AuthorizeRequest(RequestFacts request, CurrentActor actor)
    {
        if (ParticipantResource.Buyer(request.CooperativeId, request.BuyerId).Allows(actor)) return;
        if (ParticipantResource.Coordinator(request.CooperativeId, request.AssignedCoordinatorId).Allows(actor)) return;
        throw PlanAccess.Forbidden();
    }

    internal static async Task<SalesResult> Accept(SalesScope scope, long id, long? parent, CurrentActor actor, CancellationToken ct)
    {
        var (quote, request) = await Load(scope, id, parent, actor, true, ct);
        var member = quote.PlanRequest;
        var plan = member.Plan;
        if (!member.IsActive || plan.State != "Quoted" || quote.Round != plan.Round ||
            request.Status != "Open" || request.Revision != quote.RequestRevision || request.AssignedCoordinatorId != plan.CoordinatorId)
            throw PlanAccess.Superseded();

        await CheckOfferRevisions(scope, quote, plan, ct);
        var prior = quote.Acceptance;
        if (prior is null)
        {
            quote.Acceptance = new QuoteAcceptance { QuoteVersionId = id, AcceptedBy = actor.UserId, AcceptedAtUtc = DateTime.UtcNow };
            scope.Db.Add(new PlanEvent { PlanId = plan.Id, ActorId = actor.UserId, Kind = "QuoteAccepted", AtUtc = quote.Acceptance.AcceptedAtUtc });
        }
        return new SalesResult(prior is null ? 201 : 200, new { quoteVersionId = id, quote.Acceptance!.AcceptedAtUtc });
    }

    private static async Task CheckOfferRevisions(SalesScope scope, QuoteVersion quote, SalesPlan plan, CancellationToken ct)
    {
        await scope.Db.Entry(quote).Collection(q => q.Lines).Query().Include(l => l.StorageDays).LoadAsync(ct);
        var market = scope.Port<ISalesMarketplace>();
        var logistics = scope.Port<ISalesLogistics>();
        var lots = new Dictionary<long, LotFacts>();
        foreach (var line in quote.Lines.OrderBy(l => l.LotId))
        {
            var lot = await market.LotAsync(scope, line.LotId, ct);
            if (lot is null || lot.CooperativeId != plan.CooperativeId || lot.PublicationState != "Published" ||
                lot.OfferRevision != line.OfferRevision) throw PlanAccess.Superseded();
            lots.Add(lot.Id, lot);
        }
        var trip = await logistics.TripAsync(scope, plan.TripId, ct);
        var fare = await logistics.LatestFareAsync(scope, plan.Id, plan.TripId, ct);
        if (fare?.Id != quote.FareOfferId || trip is null || trip.CoordinatorId != plan.CoordinatorId ||
            trip.CooperativeId != plan.CooperativeId || trip.Status != "Open" || trip.Destination != quote.TripDestination ||
            trip.PickupFromUtc != quote.PickupFromUtc || trip.PickupToUtc != quote.PickupToUtc ||
            trip.DeliverFromUtc != quote.DeliverFromUtc || trip.DeliverToUtc != quote.DeliverToUtc)
            throw PlanAccess.Superseded();
        var days = quote.Lines.SelectMany(l => l.StorageDays.Select(day => (day, l.LotId))).OrderBy(d => d.day.BayDayId);
        foreach (var (day, lotId) in days)
        {
            var current = await logistics.BayDayAsync(scope, day.BayDayId, lots[lotId], ct);
            if (current is null || current.CooperativeId != plan.CooperativeId || !current.Eligible ||
                current.BayId != day.BayId || current.LocalDate != day.Date ||
                current.ProfileId != day.ProfileId || current.ProfileVersion != day.ProfileRevision)
                throw PlanAccess.Superseded();
        }
    }

    internal static object View(QuoteVersion q)
    {
        var produce = q.Lines.Sum(l => l.ProduceValueBdt);
        var freight = q.Lines.Sum(l => l.FreightShareBdt);
        var storage = q.Lines.Sum(l => l.StorageFeeBdt);
        var advance = q.Lines.Sum(l => l.AdvanceDueBdt);
        return new
        {
            quoteVersionId = q.Id, q.PlanRequest.RequestId, q.PlanRequest.PlanId, q.Round, q.BuyerId, q.RequestRevision,
            q.TripId, q.FareOfferId, q.Destination, q.DeliveryStartUtc, q.DeliveryEndUtc, q.TripDestination,
            q.PickupFromUtc, q.PickupToUtc, q.DeliverFromUtc, q.DeliverToUtc, q.IssuedAtUtc,
            accepted = q.Acceptance is not null, acceptedAtUtc = q.Acceptance?.AcceptedAtUtc,
            lines = q.Lines.OrderBy(l => l.LotId).Select(l => new
            {
                quoteLineId = l.Id, l.LotId, l.FarmerId, l.FarmLabel, l.CropId, l.GradeId, l.PickupPoint, l.PickupStartUtc,
                l.PickupEndUtc, l.PackingDetails, l.NetG, l.GrossG, l.Crates, l.PricePerKgBdt, l.TermCode,
                l.ProduceAdvancePct, l.ProduceValueBdt, l.FreightShareBdt, l.StorageFeeBdt, l.AdvanceDueBdt,
                storageDays = l.StorageDays.OrderBy(d => d.Date).Select(d => new {
                    d.BayDayId, d.BayId, d.Date, d.ProfileId, d.ProfileRevision, d.GrossG, d.Crates, d.FeeBdt
                })
            }), produceValueBdt = produce, freightShareBdt = freight, storageFeeBdt = storage, dueNowBdt = advance,
            totalBdt = produce + freight + storage, expectedDeliveryBalanceBdt = produce + freight + storage - advance
        };
    }
}
