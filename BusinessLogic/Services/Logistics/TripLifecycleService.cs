
using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.DTOs.Sales;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.BLL.Services.Tracking;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed class TripLifecycleService(ICommandRunner commands)
{
    public Task<CommandResponse> DispatchAsync(long tripId, CurrentActor actor,
        IReadOnlyList<string?> keys, IReadOnlyList<string?> versions, CancellationToken ct) =>
        RunAsync("dispatch", tripId, null, actor, keys, versions, ct);

    public Task<CommandResponse> CompleteAsync(long tripId, CurrentActor actor,
        IReadOnlyList<string?> keys, IReadOnlyList<string?> versions, CancellationToken ct) =>
        RunAsync("complete", tripId, null, actor, keys, versions, ct);

    public Task<CommandResponse> CancelAsync(long tripId, CancelTripDto input, CurrentActor actor,
        IReadOnlyList<string?> keys, IReadOnlyList<string?> versions, CancellationToken ct)
    {
        if (input.Dispositions is null || input.Dispositions.Any(d => d is null || d.PlanId <= 0) ||
            input.Dispositions.Select(d => d.PlanId).Distinct().Count() != input.Dispositions.Length)
            throw MarketplaceHttp.Invalid("Supply each affected plan exactly once.");

        var normalized = new CancelTripDto
        {
            Reason = MarketplaceHttp.RequiredText(input.Reason, 500, "cancellation reason"),
            Dispositions = input.Dispositions.Select(d => new TripDispositionDto
            {
                PlanId = d.PlanId,
                Disposition = MarketplaceHttp.RequiredText(d.Disposition, 240, "plan disposition")
            }).OrderBy(d => d.PlanId).ToArray()
        };

        return RunAsync("cancel", tripId, normalized, actor, keys, versions, ct);
    }

    private async Task<CommandResponse> RunAsync(string operation, long tripId, CancelTripDto? cancellation,
        CurrentActor actor, IReadOnlyList<string?> keys, IReadOnlyList<string?> versions, CancellationToken ct)
    {
        MarketplaceHttp.Positive(tripId, "trip ID");
        var key = MarketplaceHttp.ParseSubmissionKey(keys);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await commands.RunAsync(actor, "logistics.trip." + operation, tripId, key,
                    cancellation is null ? new LogisticsEmptyBody() : cancellation,
                    async (command, token) => await AuthorizeAsync(command, operation, tripId, actor, token),
                    async (command, token) =>
                    {
                        var scope = LogisticsOperations.Sales(command);
                        var planIds = await ParticipatingPlansAsync(command, tripId, token);
                        var plans = new List<SalesPlan>();

                        foreach (var id in planIds)
                            plans.Add(await scope.LockPlan(id, token));

                        var allLines = new List<long>();

                        foreach (var plan in plans)
                            allLines.AddRange(await LogisticsOperations.PlanLineIdsAsync(command.Db, plan.Id, token));

                        if (allLines.Count != 0)
                            await scope.Port<IMarketplaceOrderAllocation>().LockStockForReleaseAsync(
                                scope, allLines.Distinct().Order().ToArray(), token);

                        var repository = command.Services.GetRequiredService<LogisticsRepository>();
                        repository.RequireScope(command.Db);

                        var trip = await repository.LockTripAsync(tripId, token)
                            ?? throw LogisticsOperations.Missing();

                        var currentPlans = await ParticipatingPlansAsync(command, tripId, token);

                        if (currentPlans.Except(planIds).Any())
                            throw new BookingSetChangedException();

                        await LogisticsOperations.LockDaysAsync(repository,
                            await LogisticsOperations.PlanDayIdsAsync(command.Db, allLines, token), token);

                        await AuthorizeAsync(command, operation, tripId, actor, token);
                        MarketplaceHttp.RequireVersion(versions, trip.Version);

                        var reservations = await command.Db.TripReservations
                            .Where(r => r.TripId == tripId)
                            .OrderBy(r => r.OrderLineId)
                            .ToListAsync(token);

                        var active = reservations.Where(r => r.State != "Released").ToArray();
                        var now = LogisticsOperations.Now();
                        DateTime? transitionTime;

                        switch (operation)
                        {
                            case "dispatch":
                                if (trip.Status == "Dispatched")
                                {
                                    transitionTime = trip.DispatchedAtUtc;
                                    break;
                                }

                                if (trip.Status != "Open" || active.Length == 0 ||
                                    active.Any(r => r.State != "Collected"))
                                    throw LogisticsOperations.Conflict(
                                        "dispatch_unavailable",
                                        "Collect every active line on an open, booked trip before dispatch.");

                                foreach (var reservation in active)
                                {
                                    var source = await LogisticsOperations.SourceAsync(
                                        command.Db, reservation.OrderLineId, token);

                                    var plan = plans.Single(p => p.Id == source.Plan.Id);

                                    if (plan.State != "Confirmed")
                                        throw LogisticsOperations.Conflict(
                                            "dispatch_unavailable",
                                            "Resolve every pending plan cancellation before dispatch.");

                                    var events = await command.Db.HandlingEvents
                                        .Where(e => e.OrderLineId == reservation.OrderLineId)
                                        .Select(e => e.Kind)
                                        .ToArrayAsync(token);

                                    var storage = await command.Db.StorageReservations
                                        .Where(r => r.OrderLineId == reservation.OrderLineId)
                                        .ToArrayAsync(token);

                                    var allocation = await command.Db.LotAllocations
                                        .SingleOrDefaultAsync(
                                            a => a.OrderLineId == reservation.OrderLineId, token);

                                    if (!events.Contains("Collected") || events.Contains("Returned") ||
                                        events.Contains("Dispatched") || allocation?.State != "Collected" ||
                                        (source.Line.QuoteLine.StorageDays.Count != 0 &&
                                            (storage.Length != source.Line.QuoteLine.StorageDays.Count ||
                                             storage.Any(r => r.State != "Released") ||
                                             !events.Contains("InStorage") ||
                                             !events.Contains("StorageReleased"))))
                                        throw LogisticsOperations.Conflict(
                                            "dispatch_unavailable",
                                            "The line's collection and required storage handoffs must be complete.");
                                }

                                foreach (var reservation in active)
                                {
                                    var source = await LogisticsOperations.SourceAsync(
                                        command.Db, reservation.OrderLineId, token);

                                    reservation.State = "Dispatched";

                                    command.Db.HandlingEvents.Add(new HandlingEvent
                                    {
                                        OrderLineId = reservation.OrderLineId,
                                        Kind = "Dispatched",
                                        ActorId = actor.UserId,
                                        AtUtc = now,
                                        DispatchedNetG = source.Line.QuoteLine.NetG
                                    });
                                }

                                trip.Status = "Dispatched";
                                trip.DispatchedAtUtc = now;
                                transitionTime = now;
                                break;

                            case "complete":
                                if (trip.Status == "Completed")
                                {
                                    transitionTime = trip.CompletedAtUtc;
                                    break;
                                }

                                if (trip.Status != "Dispatched" || active.Length == 0 ||
                                    active.Any(r => r.State is not ("Dispatched" or "Received")))
                                    throw LogisticsOperations.Conflict(
                                        "completion_unavailable",
                                        "Only a dispatched trip can complete its physical journey.");

                                trip.Status = "Completed";
                                trip.CompletedAtUtc = now;
                                transitionTime = now;

                                await TrackingLifecycle.CloseAsync(
                                    command.Db, tripId, "TripCompleted", now, token);
                                break;

                            case "cancel":
                                if (trip.Status == "Cancelled")
                                    throw LogisticsOperations.Conflict(
                                        "trip_already_cancelled",
                                        "Replay the original submission key for this cancellation.");

                                if (trip.Status is not ("Open" or "Dispatched"))
                                    throw LogisticsOperations.Conflict(
                                        "cancellation_unavailable",
                                        "This trip cannot be cancelled.");

                                if (trip.Status == "Open")
                                {
                                    if (active.Length != 0)
                                        throw LogisticsOperations.Conflict(
                                            "outstanding_custody",
                                            "Cancel the owning plans and finish all returns before closing this trip.");

                                    if (cancellation!.Dispositions.Length != 0)
                                        throw MarketplaceHttp.Invalid(
                                            "Pre-dispatch closure has no dispatched plan dispositions.");

                                    foreach (var plan in plans.Where(
                                        p => p.State is "Confirmed" or "CancelPending"))
                                        throw LogisticsOperations.Conflict(
                                            "pending_plan",
                                            "Finish the owning plan's cancellation before closing this trip.");
                                }
                                else
                                {
                                    var affected = await (
                                        from reservation in command.Db.TripReservations
                                        join line in command.Db.Set<OrderLine>()
                                            on reservation.OrderLineId equals line.Id
                                        join order in command.Db.Set<SalesOrder>()
                                            on line.OrderId equals order.Id
                                        where reservation.TripId == tripId &&
                                              reservation.State != "Released"
                                        select order.PlanId)
                                        .Distinct()
                                        .OrderBy(id => id)
                                        .ToArrayAsync(token);

                                    if (!affected.SequenceEqual(
                                        cancellation!.Dispositions.Select(d => d.PlanId)))
                                        throw LogisticsOperations.Conflict(
                                            "dispositions_required",
                                            "Supply one disposition for every participating dispatched plan.");

                                    foreach (var item in cancellation.Dispositions)
                                    {
                                        var plan = plans.Single(p => p.Id == item.PlanId);

                                        if (plan.CoordinatorId != actor.UserId ||
                                            plan.CooperativeId != actor.CooperativeId)
                                            throw LogisticsOperations.Forbidden();

                                        var evidenceLine = await (
                                            from movement in command.Db.HandlingEvents
                                            join line in command.Db.Set<OrderLine>()
                                                on movement.OrderLineId equals line.Id
                                            join order in command.Db.Set<SalesOrder>()
                                                on line.OrderId equals order.Id
                                            where order.PlanId == plan.Id &&
                                                  movement.Kind == "Dispatched"
                                            orderby line.Id
                                            select (long?)line.Id)
                                            .FirstOrDefaultAsync(token)
                                            ?? throw LogisticsOperations.Conflict(
                                                "dispatch_required",
                                                "The affected plan has no dispatch evidence.");

                                        await OrderLifecycle.ResolveAsync(
                                            scope, plan, actor,
                                            new ResolutionCommand(
                                                cancellation.Reason,
                                                item.Disposition,
                                                new ResolutionEvidence(evidenceLine, "Dispatched")),
                                            token);
                                    }
                                }

                                trip.Status = "Cancelled";
                                trip.CancelledAtUtc = now;
                                trip.CancellationReason = cancellation!.Reason;
                                transitionTime = now;

                                await TrackingLifecycle.CloseAsync(
                                    command.Db, tripId, "TripCancelled", now, token);
                                break;

                            default:
                                throw new InvalidOperationException("Unknown trip transition.");
                        }

                        await command.Db.SaveChangesAsync(token);

                        return new CommandResponse(200, new
                        {
                            TripId = trip.Id,
                            trip.Status,
                            AtUtc = transitionTime,
                            PlanIds = currentPlans,
                            Etag = MarketplaceHttp.Tag(trip.Version)
                        }, trip.Version);
                    }, ct);
            }
            catch (BookingSetChangedException) when (attempt < 2)
            {
                // The runner disposed and rolled back its old context.
            }
            catch (BookingSetChangedException)
            {
                throw LogisticsOperations.Conflict(
                    "trip_changed",
                    "The booking set changed. Reload the trip and retry with the same key.");
            }
        }
    }

    private static Task AuthorizeAsync(
        CommandScope command, string operation, long tripId,
        CurrentActor actor, CancellationToken ct) =>
        operation == "cancel"
            ? LogisticsOperations.RequireTripCoordinatorAsync(
                command.Db, tripId, actor, ct)
            : LogisticsOperations.RequireTripOperatorAsync(
                command.Db, tripId, actor, ct);

    private static Task<long[]> ParticipatingPlansAsync(
        CommandScope command, long tripId, CancellationToken ct) =>
        (from reservation in command.Db.TripReservations.AsNoTracking()
         join line in command.Db.Set<OrderLine>()
             on reservation.OrderLineId equals line.Id
         join order in command.Db.Set<SalesOrder>()
             on line.OrderId equals order.Id
         where reservation.TripId == tripId
         select order.PlanId)
        .Distinct()
        .OrderBy(id => id)
        .ToArrayAsync(ct);

    private sealed class BookingSetChangedException : Exception { }
}
