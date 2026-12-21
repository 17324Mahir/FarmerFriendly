using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.BLL.Services.Tracking;

public static class TrackingLifecycle
{
    // The caller already holds the trip lock. The caller owns SaveChanges and commit.
    public static async Task CloseAsync(
        HarvestBridgeDbContext db,
        long tripId,
        string reason,
        DateTime atUtc,
        CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException(
                "Closing tracking requires the caller's transaction and trip lock.");

        var endReason = MarketplaceHttp.RequiredText(reason, 64, "end reason");
        var at = MarketplaceHttp.NormalizeUtc(atUtc, "endedAtUtc");

        var repository = new LogisticsRepository(db);

        var ids = await db.TrackingSessions
            .Where(session => session.TripId == tripId && session.EndedAtUtc == null)
            .OrderBy(session => session.Id)
            .Select(session => session.Id)
            .ToArrayAsync(ct);

        foreach (var id in ids)
        {
            // A previous call in this same unit of work may already have ended it
            // without flushing. Do not overwrite that pending closure.
            if (db.TrackingSessions.Local.Any(
                session => session.Id == id && session.EndedAtUtc is not null))
                continue;

            var session = await repository.LockSessionAsync(id, ct);

            if (session is null ||
                session.TripId != tripId ||
                session.EndedAtUtc is not null)
                continue;

            session.EndedAtUtc =
                at < session.StartedAtUtc ? session.StartedAtUtc : at;

            session.EndReason = endReason;
        }
    }
}