using HarvestBridge.Api.Modules.Sales;
using HarvestBridge.Api.Platform.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Platform.Persistence;

internal static class DatabaseReadiness
{
    internal static async Task<bool> CheckAsync(HarvestBridgeDbContext db, CancellationToken ct)
    {
        if (db.Database.IsSqlServer() && db.Database.GetMigrations().Any() &&
            (await db.Database.GetPendingMigrationsAsync(ct)).Any())
            return false;

        if (!await db.Cooperatives.AnyAsync(cooperative => cooperative.Id == Cooperative.PilotId, ct))
            return false;

        var roles = await db.Roles.Select(role => role.Name).ToArrayAsync(ct);
        if (!ParticipantRoles.All.All(role => roles.Contains(role, StringComparer.Ordinal)))
            return false;

        // Read the mapped columns even when the application has no plans yet.
        await db.Set<SalesPlan>().AsNoTracking().OrderBy(plan => plan.Id).FirstOrDefaultAsync(ct);
        return true;
    }
}
