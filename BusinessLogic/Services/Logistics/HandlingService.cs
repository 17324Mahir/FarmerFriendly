
using System.Text.Json;
using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.BLL.Services.Settlement;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using HarvestBridge.DAL.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed class HandlingService(ICommandRunner commands)
{
    public Task<CommandResponse> CollectAsync(long lineId, CurrentActor actor,
        IReadOnlyList<string?> keys, CancellationToken ct) =>
        RunAsync("Collected", lineId, null, null, actor, keys, ct);

    public Task<CommandResponse> IntakeAsync(long lineId, StorageIntakeDto input,
        CurrentActor actor, IReadOnlyList<string?> keys, CancellationToken ct)
    {
        if (input.ProfileId <= 0 || input.Answers is null ||
            input.Answers.Length is 0 or > 20 ||
            input.Answers.Any(a => a is null ||
                string.IsNullOrWhiteSpace(a.Question) || a.Question.Length > 200))
            throw MarketplaceHttp.Invalid(
                "Supply the booked profile and its complete checklist.");

        var normalized = new StorageIntakeDto
        {
            ProfileId = input.ProfileId,
            Answers = input.Answers
                .Select(a => new StorageChecklistAnswer(a.Question.Trim(), a.Passed))
                .OrderBy(a => a.Question, StringComparer.Ordinal)
                .ToArray()
        };

        return RunAsync("InStorage", lineId, normalized, null, actor, keys, ct);
    }

    public Task<CommandResponse> ReleaseAsync(long lineId, CurrentActor actor,
        IReadOnlyList<string?> keys, CancellationToken ct) =>
        RunAsync("StorageReleased", lineId, null, null, actor, keys, ct);

    public Task<CommandResponse> ReturnAsync(long lineId, PhysicalReturnDto input,
        CurrentActor actor, IReadOnlyList<string?> keys, CancellationToken ct) =>
        RunAsync("Returned", lineId, null,
            MarketplaceHttp.RequiredText(input.Evidence, 500,
                "farmer handover evidence"), actor, keys, ct);

    private Task<CommandResponse> RunAsync(
        string kind, long lineId, StorageIntakeDto? intake,
        string? returnEvidence, CurrentActor actor,
        IReadOnlyList<string?> keys, CancellationToken ct)
    {
        MarketplaceHttp.Positive(lineId, "order line ID");
        var key = MarketplaceHttp.ParseSubmissionKey(keys);

        return commands.RunAsync(
            actor, "logistics.handling." + kind, lineId, key,
            intake is not null ? intake :
                returnEvidence is not null
                    ? new PhysicalReturnDto { Evidence = returnEvidence }
                    : new LogisticsEmptyBody(),

            async (command, token) =>
                await AuthorizeAsync(command, kind, lineId, actor, token),

            async (command, token) =>
            {
                var source = await LogisticsOperations.SourceAsync(
                    command.Db, lineId, token);

                var scope = LogisticsOperations.Sales(command);
                var plan = await scope.LockPlan(source.Plan.Id, token);
                var market = scope.Port<IMarketplaceCustody>();

                var allLines = await LogisticsOperations.PlanLineIdsAsync(
                    command.Db, plan.Id, token);

                await market.LockSourcesAsync(
                    scope, plan.Id, allLines, token);

                var repository = command.Services
                    .GetRequiredService<LogisticsRepository>();

                repository.RequireScope(command.Db);

                var trip = await repository.LockTripAsync(
                    plan.TripId, token) ?? throw LogisticsOperations.Missing();

                var planDays = await LogisticsOperations.PlanDayIdsAsync(
                    command.Db, allLines, token);

                var days = await LogisticsOperations.LockDaysAsync(
                    repository, planDays, token);

                await AuthorizeAsync(command, kind, lineId, actor, token);

                var prior = await command.Db.HandlingEvents
                    .SingleOrDefaultAsync(
                        e => e.OrderLineId == lineId && e.Kind == kind,
                        token);

                var evidence = intake is null
                    ? returnEvidence
                    : JsonSerializer.Serialize(intake.Answers, ApiJson.Options);

                if (prior is not null)
                {
                    if (kind == "InStorage" &&
                        (prior.ProfileId != intake!.ProfileId ||
                         prior.ChecklistEvidence != evidence))
                        throw LogisticsOperations.Conflict(
                            "handling_conflict",
                            "This intake was already recorded with different evidence.");

                    if (kind == "Returned" &&
                        prior.ChecklistEvidence != evidence)
                        throw LogisticsOperations.Conflict(
                            "handling_conflict",
                            "This return was already recorded with different handover evidence.");

                    return View(prior);
                }

                var reservation = await command.Db.TripReservations
                    .SingleOrDefaultAsync(r => r.OrderLineId == lineId, token)
                    ?? throw LogisticsOperations.Conflict(
                        "reservation_required",
                        "This source line has no trip reservation.");

                var stay = await command.Db.StorageReservations
                    .Where(r => r.OrderLineId == lineId)
                    .ToListAsync(token);

                var now = LogisticsOperations.Now();

                var movement = new HandlingEvent
                {
                    OrderLineId = lineId,
                    Kind = kind,
                    ActorId = actor.UserId,
                    AtUtc = now
                };

                switch (kind)
                {
                    case "Collected":
                        if (plan.State != "Confirmed" ||
                            trip.Status != "Open" ||
                            reservation.State != "Held")
                            throw LogisticsOperations.Conflict(
                                "collection_unavailable",
                                "Only a confirmed, uncollected source on an open trip can be collected.");

                        await scope.Port<IAdvanceGate>()
                            .EnsureCollectableAsync(scope, lineId, token);

                        reservation.State = "Collected";
                        break;

                    case "InStorage":
                        if (plan.State != "Confirmed" ||
                            trip.Status != "Open" ||
                            reservation.State != "Collected" ||
                            stay.Count == 0 ||
                            stay.Any(r => r.State != "Held"))
                            throw LogisticsOperations.Conflict(
                                "intake_unavailable",
                                "Collect the line before its booked storage intake.");

                        await IntakeAsync(
                            command, source, stay, days, intake!, now, token);

                        foreach (var row in stay)
                            row.State = "Occupied";

                        movement.ProfileId = intake!.ProfileId;
                        movement.ChecklistEvidence = evidence;
                        break;

                    case "StorageReleased":
                        if (stay.Count == 0 ||
                            stay.Any(r => r.State != "Occupied") ||
                            !await command.Db.HandlingEvents.AnyAsync(
                                e => e.OrderLineId == lineId &&
                                     e.Kind == "InStorage", token))
                            throw LogisticsOperations.Conflict(
                                "storage_release_unavailable",
                                "Record physical intake before storage release.");

                        ReleaseStorage(stay, days);
                        break;

                    case "Returned":
                        if (plan.State != "CancelPending" ||
                            reservation.State != "Collected" ||
                            stay.Any(r => r.State == "Occupied") ||
                            await command.Db.HandlingEvents.AnyAsync(
                                e => e.OrderLineId == lineId &&
                                    (e.Kind == "Dispatched" ||
                                     e.Kind == "Received"), token))
                            throw LogisticsOperations.Conflict(
                                "return_unavailable",
                                "Return a cancelled, collected consignment after any storage custody has been released.");

                        ReleaseStorage(
                            stay.Where(r => r.State == "Held"), days);

                        if (trip.UsedGrossG < reservation.GrossG ||
                            trip.UsedCrates < reservation.Crates ||
                            trip.CommittedFareBdt < reservation.FreightShareBdt)
                            throw new InvalidOperationException(
                                "The trip's used capacity is inconsistent.");

                        trip.UsedGrossG -= reservation.GrossG;
                        trip.UsedCrates -= reservation.Crates;
                        trip.CommittedFareBdt -= reservation.FreightShareBdt;
                        reservation.State = "Released";
                        movement.ChecklistEvidence = returnEvidence;
                        break;

                    default:
                        throw new InvalidOperationException(
                            "Unknown handling command.");
                }

                command.Db.HandlingEvents.Add(movement);
                await command.Db.SaveChangesAsync(token);

                if (kind == "Collected")
                    await market.MarkCollectedAsync(
                        scope, plan.Id, [lineId], token);

                if (kind == "Returned")
                    await market.ReturnToFarmerAsync(
                        scope, plan.Id, [lineId], token);

                await OrderLifecycle.UpdateFromEvidenceAsync(
                    scope, plan.Id, actor, token);

                return View(movement);
            }, ct);
    }

    private static async Task AuthorizeAsync(
        CommandScope command, string kind, long lineId,
        CurrentActor actor, CancellationToken ct)
    {
        var source = await LogisticsOperations.SourceAsync(
            command.Db, lineId, ct);

        if (source.Plan.CooperativeId != actor.CooperativeId)
            throw LogisticsOperations.Forbidden();

        if (kind is "Collected" or "Returned")
        {
            await LogisticsOperations.RequireTripOperatorAsync(
                command.Db, source.Plan.TripId, actor, ct,
                kind == "Collected");
            return;
        }

        var providers = await (
            from reservation in command.Db.StorageReservations
            join day in command.Db.BayDays
                on reservation.BayDayId equals day.Id
            join bay in command.Db.StorageBays
                on day.BayId equals bay.Id
            where reservation.OrderLineId == lineId
            select bay.ProviderId)
            .Distinct()
            .ToArrayAsync(ct);

        if (providers.Length != 1)
            throw LogisticsOperations.Conflict(
                "storage_not_booked",
                "The line needs one booked storage provider.");

        await LogisticsOperations.RequireProviderAsync(
            command.Db, providers[0], actor,
            ParticipantRoles.StorageOperator, "Storage", ct,
            kind == "InStorage");
    }

    private static async Task IntakeAsync(
        CommandScope command,
        LogisticsOperations.Source source,
        IReadOnlyList<StorageReservation> stay,
        IReadOnlyDictionary<long, BayDay> days,
        StorageIntakeDto input,
        DateTime now,
        CancellationToken ct)
    {
        if (stay.Any(r => r.ProfileId != input.ProfileId) ||
            stay.Select(r => days[r.BayDayId].BayId)
                .Distinct().Count() != 1)
            throw LogisticsOperations.Conflict(
                "storage_profile",
                "Use the exact profile and bay accepted for the complete stay.");

        var profile = await command.Db.StorageProfiles
            .SingleOrDefaultAsync(p => p.Id == input.ProfileId, ct)
            ?? throw LogisticsOperations.Conflict(
                "storage_profile",
                "The accepted handling profile was not found.");

        var bayId = days[stay[0].BayDayId].BayId;

        var bay = await command.Db.StorageBays
            .SingleAsync(b => b.Id == bayId, ct);

        if (profile.ProviderId != bay.ProviderId ||
            stay.Any(r => days[r.BayDayId].ProfileId != profile.Id))
            throw LogisticsOperations.Conflict(
                "storage_profile",
                "The published profile no longer matches the reservation.");

        var handler = StorageHandlingFactory.For(profile);

        if (!handler.Eligible(
            LogisticsOperations.FrozenLot(
                source.Line.QuoteLine, source.Plan.CooperativeId)))
            throw LogisticsOperations.Conflict(
                "storage_profile",
                "This produce and packing are not eligible for the accepted profile.");

        handler.Validate(input.Answers);

        var localDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTimeFromUtc(
                now,
                TimeZoneInfo.FindSystemTimeZoneById("Asia/Dhaka")));

        var today = days.Values.SingleOrDefault(
            d => d.BayId == bayId && d.LocalDate == localDate);

        if (today is null ||
            !stay.Any(r => r.BayDayId == today.Id))
            throw LogisticsOperations.Conflict(
                "storage_date",
                "Physical intake must occur during the booked stay; arrange a revised booking otherwise.");

        var occupied = await (
            from reservation in command.Db.StorageReservations
            join day in command.Db.BayDays
                on reservation.BayDayId equals day.Id
            where day.BayId == bayId &&
                  reservation.State == "Occupied"
            select new
            {
                reservation.OrderLineId,
                reservation.GrossG,
                reservation.Crates
            })
            .Distinct()
            .ToArrayAsync(ct);

        var occupiedG = occupied.Sum(r => (decimal)r.GrossG);
        var occupiedCrates = occupied.Sum(r => (long)r.Crates);

        var line = source.Line.QuoteLine;

        if (line.GrossG > today.MaxGrossG - occupiedG ||
            line.Crates > today.MaxCrates - occupiedCrates)
            throw LogisticsOperations.Conflict(
                "physical_storage_capacity",
                "Existing physical custody, including overdue stays, leaves insufficient space.");
    }

    private static void ReleaseStorage(
        IEnumerable<StorageReservation> reservations,
        IReadOnlyDictionary<long, BayDay> days)
    {
        foreach (var reservation in reservations)
        {
            if (reservation.State == "Released")
                continue;

            var day = days[reservation.BayDayId];

            if (day.UsedGrossG < reservation.GrossG ||
                day.UsedCrates < reservation.Crates)
                throw new InvalidOperationException(
                    "The storage day's used capacity is inconsistent.");

            day.UsedGrossG -= reservation.GrossG;
            day.UsedCrates -= reservation.Crates;
            reservation.State = "Released";
        }
    }

    private static CommandResponse View(HandlingEvent e) =>
        new(200, new
        {
            EventId = e.Id,
            e.OrderLineId,
            Kind = e.Kind,
            e.AtUtc
        });
}
