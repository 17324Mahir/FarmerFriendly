using HarvestBridge.Api.Platform.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Modules.Sales.Planning;

internal static class QuoteIssuer
{
    private static readonly TimeZoneInfo Dhaka = TimeZoneInfo.FindSystemTimeZoneById("Asia/Dhaka");

    internal static async Task<SalesResult> Issue(SalesScope scope, long id, QuoteRoundInput input,
        CurrentActor actor, HttpRequest http, CancellationToken ct)
    {
        var plan = await PlanAccess.CoordinatorPlan(scope, id, actor, ct);
        SalesHttp.RequireVersion(http, plan.Version);
        if (plan.State is not ("Draft" or "Quoted")) throw PlanAccess.Conflict("This plan cannot issue quotes.");

        var members = await scope.Db.Set<PlanRequest>().Where(m => m.PlanId == id && m.IsActive)
            .OrderBy(m => m.RequestId).ToListAsync(ct);
        if (!members.Select(m => m.RequestId).SequenceEqual(input.Requests.Select(r => r.RequestId)))
            throw PlanningInput.Invalid("The round must quote all current plan members exactly once.");
        var requests = new Dictionary<long, RequestFacts>();
        foreach (var member in members)
            requests[member.RequestId] = await PlanAccess.Request(scope, member.RequestId, actor, ct);

        var lines = input.Requests.SelectMany(r => r.Lines).ToArray();
        var lots = new Dictionary<long, LotFacts>();
        foreach (var group in lines.GroupBy(l => l.LotId).OrderBy(g => g.Key))
        {
            var lot = await scope.Port<ISalesMarketplace>().LotAsync(scope, group.Key, ct);
            if (lot is null || lot.CooperativeId != actor.CooperativeId) throw PlanAccess.Missing();
            if (lot.PublicationState != "Published" || group.Sum(l => (decimal)l.NetG) > lot.AvailableG)
                throw new SalesError(409, "stock_unavailable", "A source lot cannot supply the pooled quantity.");
            lots.Add(group.Key, lot);
        }
        var trip = await PlanAccess.Trip(scope, plan.TripId, actor, ct);
        foreach (var request in requests.Values) PlanAccess.RequireOpen(request, actor, trip);
        var logistics = scope.Port<ISalesLogistics>();
        var fare = await logistics.LatestFareAsync(scope, plan.Id, trip.Id, ct);
        if (fare is null || fare.Id != input.FareOfferId || fare.PlanId != plan.Id || fare.TripId != trip.Id)
            throw PlanAccess.Superseded();
        if (lines.Sum(l => (decimal)l.GrossG) > trip.FreeGrossG || lines.Sum(l => (decimal)l.Crates) > trip.FreeCrates ||
            fare.AmountBdt > trip.RemainingFareBdt)
            throw new SalesError(409, "trip_capacity", "The trip cannot carry this load or cover its fare.");

        var storage = new Dictionary<(long Lot, long Day), BayDayFacts>();
        var storageInputs = lines.SelectMany(l => l.StorageDays.Select(d => (Line: l, Day: d)));
        foreach (var group in storageInputs.GroupBy(s => s.Day.BayDayId).OrderBy(g => g.Key))
        {
            var gross = group.Sum(s => (decimal)s.Line.GrossG);
            var crates = group.Sum(s => (decimal)s.Line.Crates);
            foreach (var lotId in group.Select(s => s.Line.LotId).Distinct().Order())
            {
                var facts = await logistics.BayDayAsync(scope, group.Key, lots[lotId], ct);
                if (facts is null || facts.CooperativeId != actor.CooperativeId || !facts.Eligible ||
                    gross > facts.FreeGrossG || crates > facts.FreeCrates)
                    throw new SalesError(409, "storage_capacity", "The requested bay-day cannot accommodate this load.");
                storage.Add((lotId, group.Key), facts);
            }
        }

        var shares = QuotePricing.SplitFare(fare.AmountBdt, input.Requests);
        var now = DateTime.UtcNow;
        plan.Round = checked(plan.Round + 1);
        var versions = new List<QuoteVersion>();
        foreach (var (member, proposal) in members.Zip(input.Requests))
        {
            var request = requests[member.RequestId];
            if (proposal.Lines.Sum(l => (decimal)l.NetG) != request.RequestedG)
                throw PlanningInput.Invalid("Source lines must cover the exact requested grams.");
            var version = new QuoteVersion
            {
                PlanRequest = member, Round = plan.Round, RequestRevision = request.Revision,
                TripId = trip.Id, FareOfferId = fare.Id, BuyerId = request.BuyerId,
                Destination = request.Destination, DeliveryStartUtc = request.DeliveryStartUtc, DeliveryEndUtc = request.DeliveryEndUtc,
                TripDestination = trip.Destination, PickupFromUtc = trip.PickupFromUtc, PickupToUtc = trip.PickupToUtc,
                DeliverFromUtc = trip.DeliverFromUtc, DeliverToUtc = trip.DeliverToUtc, IssuedBy = actor.UserId, IssuedAtUtc = now
            };
            foreach (var source in proposal.Lines)
                version.Lines.Add(Freeze(source, request, lots[source.LotId], trip, shares[(request.Id, source.LotId)], storage));
            versions.Add(version);
            scope.Db.Add(version);
        }
        plan.State = "Quoted";
        scope.Db.Add(new PlanEvent { PlanId = id, ActorId = actor.UserId, Kind = "QuotesIssued", AtUtc = now });
        await scope.Db.SaveChangesAsync(ct);
        return new SalesResult(201, new { planId = id, plan.Round, quotes = versions.Select(q =>
            new { q.PlanRequest.RequestId, quoteVersionId = q.Id }).ToArray() }, plan.Version);
    }

    private static QuoteLine Freeze(QuoteLineInput source, RequestFacts request, LotFacts lot, TripFacts trip,
        decimal freight, Dictionary<(long, long), BayDayFacts> storage)
    {
        var pickup = lot.PickupStartUtc > trip.PickupFromUtc ? lot.PickupStartUtc : trip.PickupFromUtc;
        var lastPickup = lot.PickupEndUtc < trip.PickupToUtc ? lot.PickupEndUtc : trip.PickupToUtc;
        var lastDelivery = request.DeliveryEndUtc < trip.DeliverToUtc ? request.DeliveryEndUtc : trip.DeliverToUtc;
        if (lot.CropId != request.CropId || lot.GradeId != request.GradeId || pickup >= lastPickup || pickup >= lastDelivery)
            throw PlanAccess.Conflict("A source does not match the requested crop, grade or feasible trip windows.");
        var days = source.StorageDays.Select(d => (Facts: storage[(source.LotId, d.BayDayId)], d.FeeBdt))
            .OrderBy(d => d.Facts.LocalDate).ToArray();
        if (request.StorageFrom.HasValue != request.StorageUntil.HasValue)
            throw PlanAccess.Conflict("The request has an incomplete storage interval.");
        if (request.StorageFrom is DateOnly from && request.StorageUntil is DateOnly until)
        {
            if (from >= until || days.Length != until.DayNumber - from.DayNumber ||
                days.Where((d, index) => d.Facts.LocalDate.DayNumber != from.DayNumber + index).Any() ||
                days.Select(d => (d.Facts.BayId, d.Facts.ProfileId, d.Facts.ProfileVersion)).Distinct().Count() != 1 ||
                LocalDay(pickup) > from || LocalDay(lastDelivery.AddTicks(-1)) < until)
                throw PlanAccess.Conflict("Storage must cover the full stay in one eligible bay and fit the trip windows.");
        }
        else if (days.Length != 0)
            throw PlanningInput.Invalid("The buyer did not request storage.");
        var (produce, advance) = QuotePricing.PriceLine(lot, source.NetG, freight);
        var fee = days.Sum(d => d.FeeBdt);
        if (fee > PlanningInput.MaxBdt) throw PlanningInput.Invalid("The storage total exceeds the supported range.");
        var line = new QuoteLine
        {
            LotId = lot.Id, OfferRevision = lot.OfferRevision, FarmerId = lot.FarmerId, FarmLabel = lot.FarmLabel,
            CropId = lot.CropId, GradeId = lot.GradeId, PickupPoint = lot.PickupPoint, PickupStartUtc = lot.PickupStartUtc,
            PickupEndUtc = lot.PickupEndUtc, PackingDetails = lot.PackingDetails, NetG = source.NetG, GrossG = source.GrossG, Crates = source.Crates,
            PricePerKgBdt = lot.PricePerKgBdt, TermCode = lot.TermCode, ProduceAdvancePct = lot.ProduceAdvancePct,
            ProduceValueBdt = produce, FreightShareBdt = freight, StorageFeeBdt = fee, AdvanceDueBdt = advance
        };
        foreach (var (facts, charge) in days)
            line.StorageDays.Add(new QuoteStorageDay { BayDayId = facts.Id, BayId = facts.BayId, Date = facts.LocalDate,
                ProfileId = facts.ProfileId, ProfileRevision = facts.ProfileVersion, GrossG = source.GrossG, Crates = source.Crates, FeeBdt = charge });
        return line;
    }

    private static DateOnly LocalDay(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Dhaka));
}
