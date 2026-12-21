using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Planning;

using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.BLL.Services.Logistics;

internal static class LogisticsOperations
{
    internal static LogisticsRepository Repository(CommandScope command)
    {
        var repository = command.Services.GetRequiredService<LogisticsRepository>();
        repository.RequireScope(command.Db);
        return repository;
    }

    internal static SalesScope Sales(CommandScope command) =>
        new(command.Db, command.Services, command.Services.GetRequiredService<SalesRepository>());

    internal static DateTime Now() =>
        new(DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond * TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);

    internal static CommandException Conflict(string code, string message) => new(409, code, message);
    internal static CommandException Missing(string message = "The logistics resource was not found.") => new(404, "not_found", message);
    internal static CommandException Forbidden() => new(403, "forbidden", "Access denied.");

    internal static async Task RequireProviderAsync(LogisticsRepository data, long providerId,
        CurrentActor actor, string role, string kind, CancellationToken ct, bool requireActive = false)
    {
        if (actor.Role != role || actor.UserId <= 0) throw Forbidden();
        var allowed = await data.HasProviderAccessAsync(
            providerId, actor.UserId, actor.CooperativeId, kind, requireActive, ct);
        if (!allowed) throw Forbidden();
    }

    internal static async Task<long> TripProviderAsync(LogisticsRepository data, long tripId, CancellationToken ct)
    {
        return await data.FindTripProviderIdAsync(tripId, ct) ?? throw Missing();
    }

    internal static async Task RequireTripOperatorAsync(LogisticsRepository data, long tripId,
        CurrentActor actor, CancellationToken ct, bool active = false)
    {
        await RequireProviderAsync(data, await TripProviderAsync(data, tripId, ct), actor,
            ParticipantRoles.TransportOperator, "Transport", ct, active);
    }

    internal static async Task RequireTripCoordinatorAsync(LogisticsRepository data, long tripId,
        CurrentActor actor, CancellationToken ct)
    {
        if (actor.Role != ParticipantRoles.Coordinator) throw Forbidden();
        var allowed = await data.IsTripCoordinatorAsync(tripId, actor.UserId, actor.CooperativeId, ct);
        if (!allowed) throw Forbidden();
    }

    internal static async Task<LineSource> SourceAsync(LogisticsRepository data, long lineId, CancellationToken ct) =>
        await data.FindLineSourceAsync(lineId, ct) ?? throw Missing();

    // The parent bay lock serializes physical occupancy across service dates.
    internal static async Task<IReadOnlyDictionary<long, BayDay>> LockDaysAsync(
        LogisticsRepository repository, IEnumerable<long> ids, CancellationToken ct)
    {
        var keys = ids.Distinct().Order().ToArray();
        var parents = await repository.ListDayBayIdsAsync(keys, ct);
        foreach (var bay in parents)
            _ = await repository.LockBayAsync(bay, ct) ?? throw Missing("A storage bay was removed.");
        var result = new Dictionary<long, BayDay>();
        foreach (var id in keys)
            result.Add(id, await repository.LockDayAsync(id, ct) ?? throw Conflict("storage_capacity", "A required storage day is unavailable."));
        return result;
    }

    internal static LotFacts FrozenLot(QuoteLine line, int cooperativeId) =>
        new(line.LotId, cooperativeId, line.FarmerId, line.FarmLabel, line.CropId, line.GradeId,
            line.NetG, line.PricePerKgBdt, line.TermCode, line.ProduceAdvancePct,
            line.PickupPoint, line.PickupStartUtc, line.PickupEndUtc, "Published",
            line.OfferRevision, line.PackingDetails);

}
