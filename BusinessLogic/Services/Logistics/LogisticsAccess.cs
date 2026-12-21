
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.BLL.Services.Logistics;

public static class LogisticsAccess
{
    public static async Task ActiveAsync(
        HarvestBridgeDbContext db,
        CurrentActor actor,
        CancellationToken ct,
        params string[] roles)
    {
        if (!roles.Contains(actor.Role) ||
            !await (
                from user in db.Users
                join membership in db.UserRoles on user.Id equals membership.UserId
                join role in db.Roles on membership.RoleId equals role.Id
                where user.Id == actor.UserId &&
                      user.IsActive &&
                      user.CooperativeId == actor.CooperativeId &&
                      role.Name == actor.Role
                select user.Id
            ).AnyAsync(ct))
        {
            throw CapacityRules.Forbidden();
        }
    }

    public static async Task<Provider> ProviderAsync(
        HarvestBridgeDbContext db,
        long providerId,
        CurrentActor actor,
        string kind,
        CancellationToken ct)
    {
        var requiredRole = kind == "Transport"
            ? ParticipantRoles.TransportOperator
            : ParticipantRoles.StorageOperator;

        await ActiveAsync(db, actor, ct, requiredRole);

        var provider = await db.Providers.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == providerId, ct)
            ?? throw CapacityRules.Missing("Provider not found.");

        if (!provider.IsActive ||
            provider.Kind != kind ||
            provider.CooperativeId != actor.CooperativeId ||
            !await db.ProviderStaff.AnyAsync(
                s => s.ProviderId == provider.Id &&
                     s.UserId == actor.UserId, ct))
        {
            throw CapacityRules.Forbidden();
        }

        return provider;
    }

    public static async Task<Trip> TripAsync(
        HarvestBridgeDbContext db,
        long tripId,
        CurrentActor actor,
        bool allowCoordinator,
        CancellationToken ct)
    {
        var trip = await db.Trips.AsNoTracking()
            .SingleOrDefaultAsync(t => t.Id == tripId, ct)
            ?? throw CapacityRules.Missing("Trip not found.");

        var provider = await (
            from vehicle in db.Vehicles
            join item in db.Providers on vehicle.ProviderId equals item.Id
            where vehicle.Id == trip.VehicleId
            select item
        ).AsNoTracking().SingleAsync(ct);

        if (allowCoordinator && actor.Role == ParticipantRoles.Coordinator)
        {
            await ActiveAsync(db, actor, ct, ParticipantRoles.Coordinator);

            if (trip.CoordinatorId != actor.UserId ||
                provider.CooperativeId != actor.CooperativeId)
            {
                throw CapacityRules.Forbidden();
            }
        }
        else
        {
            await ProviderAsync(db, provider.Id, actor, "Transport", ct);
        }

        return trip;
    }

    public static async Task<StorageBay> BayAsync(
        HarvestBridgeDbContext db,
        long bayId,
        CurrentActor actor,
        CancellationToken ct)
    {
        var bay = await db.StorageBays.AsNoTracking()
            .SingleOrDefaultAsync(b => b.Id == bayId, ct)
            ?? throw CapacityRules.Missing("Storage bay not found.");

        await ProviderAsync(db, bay.ProviderId, actor, "Storage", ct);

        return bay;
    }

    public static async Task DriverAsync(
        HarvestBridgeDbContext db,
        int? driverId,
        Provider provider,
        CancellationToken ct)
    {
        if (!driverId.HasValue)
            return;

        var valid = await (
            from user in db.Users
            join membership in db.UserRoles on user.Id equals membership.UserId
            join role in db.Roles on membership.RoleId equals role.Id
            join staff in db.ProviderStaff on user.Id equals staff.UserId
            where user.Id == driverId &&
                  user.IsActive &&
                  user.CooperativeId == provider.CooperativeId &&
                  role.Name == ParticipantRoles.Driver &&
                  staff.ProviderId == provider.Id
            select user.Id
        ).AnyAsync(ct);

        if (!valid)
        {
            throw CapacityRules.Invalid(
                "Choose an active driver belonging to this transport provider.");
        }
    }
}
