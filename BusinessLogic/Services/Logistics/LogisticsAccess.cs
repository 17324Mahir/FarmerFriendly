using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Logistics;

public static class LogisticsAccess
{
    public static async Task ActiveAsync(
        LogisticsRepository data,
        CurrentActor actor,
        CancellationToken ct,
        params string[] roles)
    {
        if (!roles.Contains(actor.Role) ||
            !await data.HasActiveRoleAsync(
                actor.UserId, actor.CooperativeId, actor.Role, ct))
        {
            throw CapacityRules.Forbidden();
        }
    }

    public static async Task<Provider> ProviderAsync(
        LogisticsRepository data,
        long providerId,
        CurrentActor actor,
        string kind,
        CancellationToken ct)
    {
        var requiredRole = kind == "Transport"
            ? ParticipantRoles.TransportOperator
            : ParticipantRoles.StorageOperator;

        await ActiveAsync(data, actor, ct, requiredRole);

        var provider = await data.FindProviderAsync(providerId, ct)
            ?? throw CapacityRules.Missing("Provider not found.");

        if (!provider.IsActive ||
            provider.Kind != kind ||
            provider.CooperativeId != actor.CooperativeId ||
            !await data.IsProviderStaffAsync(provider.Id, actor.UserId, ct))
        {
            throw CapacityRules.Forbidden();
        }

        return provider;
    }

    public static async Task<Trip> TripAsync(
        LogisticsRepository data,
        long tripId,
        CurrentActor actor,
        bool allowCoordinator,
        CancellationToken ct)
    {
        var trip = await data.FindTripAsync(tripId, ct)
            ?? throw CapacityRules.Missing("Trip not found.");

        var provider = await data.GetVehicleProviderAsync(trip.VehicleId, ct);

        if (allowCoordinator && actor.Role == ParticipantRoles.Coordinator)
        {
            await ActiveAsync(data, actor, ct, ParticipantRoles.Coordinator);

            if (trip.CoordinatorId != actor.UserId ||
                provider.CooperativeId != actor.CooperativeId)
            {
                throw CapacityRules.Forbidden();
            }
        }
        else
        {
            await ProviderAsync(data, provider.Id, actor, "Transport", ct);
        }

        return trip;
    }

    public static async Task<StorageBay> BayAsync(
        LogisticsRepository data,
        long bayId,
        CurrentActor actor,
        CancellationToken ct)
    {
        var bay = await data.FindBayAsync(bayId, ct)
            ?? throw CapacityRules.Missing("Storage bay not found.");

        await ProviderAsync(data, bay.ProviderId, actor, "Storage", ct);

        return bay;
    }

    public static async Task DriverAsync(
        LogisticsRepository data,
        int? driverId,
        Provider provider,
        CancellationToken ct)
    {
        if (!driverId.HasValue)
            return;

        var valid =
            await data.HasActiveRoleAsync(
                driverId.Value, provider.CooperativeId, ParticipantRoles.Driver, ct) &&
            await data.IsProviderStaffAsync(provider.Id, driverId.Value, ct);

        if (!valid)
        {
            throw CapacityRules.Invalid(
                "Choose an active driver belonging to this transport provider.");
        }
    }
}
