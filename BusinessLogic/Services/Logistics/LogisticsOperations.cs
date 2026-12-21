using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.BLL.Services.Logistics;

internal static class LogisticsOperations
{
    internal static SalesScope Sales(CommandScope command) =>
        new(command.Db, command.Services, command.Services.GetRequiredService<SalesRepository>());

    internal static DateTime Now() =>
        new(DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond * TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);

    internal static CommandException Conflict(string code, string message) => new(409, code, message);
    internal static CommandException Missing(string message = "The logistics resource was not found.") => new(404, "not_found", message);
    internal static CommandException Forbidden() => new(403, "forbidden", "Access denied.");

    internal static async Task RequireProviderAsync(HarvestBridgeDbContext db, long providerId,
        CurrentActor actor, string role, string kind, CancellationToken ct, bool requireActive = false)
    {
        if (actor.Role != role || actor.UserId <= 0) throw Forbidden();
        var allowed = await (from provider in db.Providers
                             join staff in db.ProviderStaff on provider.Id equals staff.ProviderId
                             where provider.Id == providerId && provider.CooperativeId == actor.CooperativeId &&
                                 provider.Kind == kind && (!requireActive || provider.IsActive) && staff.UserId == actor.UserId
                             select provider.Id).AnyAsync(ct);
        if (!allowed) throw Forbidden();
    }

    internal static async Task<long> TripProviderAsync(HarvestBridgeDbContext db, long tripId, CancellationToken ct)
    {
        return await (from trip in db.Trips
                      join vehicle in db.Vehicles on trip.VehicleId equals vehicle.Id
                      where trip.Id == tripId
                      select (long?)vehicle.ProviderId).SingleOrDefaultAsync(ct) ?? throw Missing();
    }

    internal static async Task RequireTripOperatorAsync(HarvestBridgeDbContext db, long tripId,
        CurrentActor actor, CancellationToken ct, bool active = false)
    {
        await RequireProviderAsync(db, await TripProviderAsync(db, tripId, ct), actor,
            ParticipantRoles.TransportOperator, "Transport", ct, active);
    }

    internal static async Task RequireTripCoordinatorAsync(HarvestBridgeDbContext db, long tripId,
        CurrentActor actor, CancellationToken ct)
    {
        if (actor.Role != ParticipantRoles.Coordinator) throw Forbidden();
        var allowed = await (from trip in db.Trips
                             join vehicle in db.Vehicles on trip.VehicleId equals vehicle.Id
                             join provider in db.Providers on vehicle.ProviderId equals provider.Id
                             where trip.Id == tripId && trip.CoordinatorId == actor.UserId &&
                                 provider.CooperativeId == actor.CooperativeId
                             select trip.Id).AnyAsync(ct);
        if (!allowed) throw Forbidden();
    }

    internal static async Task<Source> SourceAsync(HarvestBridgeDbContext db, long lineId, CancellationToken ct)
    {
        var line = await db.Set<OrderLine>().AsNoTracking().Include(l => l.QuoteLine)
            .ThenInclude(q => q.StorageDays).SingleOrDefaultAsync(l => l.Id == lineId, ct) ?? throw Missing();
        var order = await db.Set<SalesOrder>().AsNoTracking().SingleAsync(o => o.Id == line.OrderId, ct);
        var plan = await db.Set<SalesPlan>().AsNoTracking().SingleAsync(p => p.Id == order.PlanId, ct);
        return new Source(line, order, plan);
    }

    // The parent bay lock serializes physical occupancy across service dates.
    internal static async Task<IReadOnlyDictionary<long, BayDay>> LockDaysAsync(
        LogisticsRepository repository, IEnumerable<long> ids, CancellationToken ct)
    {
        var keys = ids.Distinct().Order().ToArray();
        var parents = await repository.Db.BayDays.AsNoTracking().Where(d => keys.Contains(d.Id))
            .Select(d => d.BayId).Distinct().OrderBy(id => id).ToArrayAsync(ct);
        foreach (var bay in parents)
            _ = await repository.LockBayAsync(bay, ct) ?? throw Missing("A storage bay was removed.");
        var result = new Dictionary<long, BayDay>();
        foreach (var id in keys)
            result.Add(id, await repository.LockDayAsync(id, ct) ?? throw Conflict("storage_capacity", "A required storage day is unavailable."));
        return result;
    }

    internal static async Task<long[]> PlanLineIdsAsync(HarvestBridgeDbContext db, long planId, CancellationToken ct) =>
        await (from line in db.Set<OrderLine>()
               join order in db.Set<SalesOrder>() on line.OrderId equals order.Id
               where order.PlanId == planId
               orderby line.Id
               select line.Id).ToArrayAsync(ct);

    internal static async Task<long[]> PlanDayIdsAsync(HarvestBridgeDbContext db,
        IReadOnlyList<long> lineIds, CancellationToken ct) =>
        await db.StorageReservations.Where(r => lineIds.Contains(r.OrderLineId))
            .Select(r => r.BayDayId).Distinct().OrderBy(id => id).ToArrayAsync(ct);

    internal static LotFacts FrozenLot(QuoteLine line, int cooperativeId) =>
        new(line.LotId, cooperativeId, line.FarmerId, line.FarmLabel, line.CropId, line.GradeId,
            line.NetG, line.PricePerKgBdt, line.TermCode, line.ProduceAdvancePct,
            line.PickupPoint, line.PickupStartUtc, line.PickupEndUtc, "Published",
            line.OfferRevision, line.PackingDetails);

    internal sealed record Source(OrderLine Line, SalesOrder Order, SalesPlan Plan);
}