using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.DAL.EF;

internal static class DatabaseReadiness
{
    internal static async Task<bool> CheckAsync(
        HarvestBridgeDbContext db,
        CancellationToken ct)
    {
        if (db.Database.IsSqlServer())
        {
            if (db.Database.HasPendingModelChanges() ||
                (await db.Database.GetPendingMigrationsAsync(ct)).Any())
                return false;
        }

        if (!await db.Cooperatives.AnyAsync(
            cooperative => cooperative.Id == Cooperative.PilotId, ct))
            return false;

        var roles = await db.Roles
            .Select(role => role.Name)
            .ToArrayAsync(ct);

        if (!ParticipantRoles.All.All(
            role => roles.Contains(role, StringComparer.Ordinal)))
            return false;

        // Read the mapped columns even when the application has no plans yet.
        await db.Set<SalesPlan>().AsNoTracking()
            .OrderBy(plan => plan.Id).FirstOrDefaultAsync(ct);

        await db.Lots.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        await db.Requests.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        await db.LotAllocations.AsNoTracking()
            .OrderBy(row => row.OrderLineId).FirstOrDefaultAsync(ct);

        await db.Providers.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        await db.ProviderStaff.AsNoTracking()
            .OrderBy(row => row.ProviderId)
            .ThenBy(row => row.UserId).FirstOrDefaultAsync(ct);

        await db.Vehicles.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        await db.Trips.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        await db.FareOffers.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        await db.StorageProfiles.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        await db.StorageBays.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        await db.BayDays.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        await db.TripReservations.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        await db.StorageReservations.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        await db.HandlingEvents.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        await db.TrackingSessions.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        await db.TrackingSamples.AsNoTracking()
            .OrderBy(row => row.Id).FirstOrDefaultAsync(ct);

        return true;
    }
}