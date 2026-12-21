using System.Security.Cryptography;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.DAL.Repositories;

// Marketplace records that Sales reads and claims inside its own transaction.
public sealed class SalesMarketplaceRepository(HarvestBridgeDbContext db)
{
    public bool HasActiveTransaction => db.Database.CurrentTransaction is not null;

    public Task<BuyerRequest?> FindRequestAsync(long id, CancellationToken ct) =>
        db.Requests.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, ct);

    public Task<Lot?> FindLotWithFarmerAsync(long id, CancellationToken ct) =>
        db.Lots.AsNoTracking().Include(row => row.Farmer).SingleOrDefaultAsync(row => row.Id == id, ct);

    // Assigns the coordinator only while the request is open, unassigned and unchanged.
    public async Task<bool> TryClaimRequestAsync(long id, int cooperativeId, int coordinatorId,
        byte[] expectedVersion, CancellationToken ct)
    {
        var candidate = db.Requests.Where(request =>
            request.Id == id && request.CooperativeId == cooperativeId && request.Status == "Open" &&
            request.AssignedCoordinatorId == null && request.Version == expectedVersion);

        if (db.Database.IsSqlServer())
            return await candidate.ExecuteUpdateAsync(update => update
                .SetProperty(request => request.AssignedCoordinatorId, (int?)coordinatorId), ct) == 1;

        // ExecuteUpdate bypasses SaveChanges and the SQLite version helper.
        var nextVersion = RandomNumberGenerator.GetBytes(8);
        return await candidate.ExecuteUpdateAsync(update => update
            .SetProperty(request => request.AssignedCoordinatorId, (int?)coordinatorId)
            .SetProperty(request => request.Version, nextVersion), ct) == 1;
    }
}
