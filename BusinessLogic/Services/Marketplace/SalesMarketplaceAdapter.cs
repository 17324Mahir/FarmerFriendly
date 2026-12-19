using System.Security.Cryptography;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.BLL.Services.Marketplace
{
    public class SalesMarketplaceAdapter : ISalesMarketplace
    {
        public async Task<RequestFacts?> RequestAsync(
            SalesScope scope,
            long id,
            CancellationToken cancellationToken)
        {
            var request = await scope.Db.Requests
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    row => row.Id == id,
                    cancellationToken);

            return request is null ? null : Facts(request);
        }

        public async Task<LotFacts?> LotAsync(
            SalesScope scope,
            long id,
            CancellationToken cancellationToken)
        {
            var lot = await scope.Db.Lots
                .AsNoTracking()
                .Include(row => row.Farmer)
                .SingleOrDefaultAsync(
                    row => row.Id == id,
                    cancellationToken);

            if (lot is null)
            {
                return null;
            }

            // These private fields stay inside
            // Sales' authorized quotation workflow.
            return new LotFacts(
                lot.Id,
                lot.CooperativeId,
                lot.FarmerId,
                lot.Farmer?.DisplayName ?? "",
                lot.CropId,
                lot.GradeId,
                lot.AvailableG,
                lot.PricePerKg,
                lot.PaymentTerm,
                lot.AdvancePercent,
                lot.PickupPoint,
                lot.PickupStartUtc,
                lot.PickupEndUtc,
                lot.PublicationState,
                lot.OfferRevision,
                lot.PackingDetails);
        }

        public async Task<RequestFacts> ClaimAsync(
            SalesScope scope,
            long id,
            int cooperativeId,
            int coordinatorId,
            byte[] expectedVersion,
            CancellationToken cancellationToken)
        {
            if (scope.Db.Database.CurrentTransaction is null)
            {
                throw new InvalidOperationException(
                    "A request claim must use the caller's transaction.");
            }

            var candidate = scope.Db.Requests.Where(request =>
                request.Id == id &&
                request.CooperativeId == cooperativeId &&
                request.Status == "Open" &&
                request.AssignedCoordinatorId == null &&
                request.Version == expectedVersion);

            int changed;

            if (scope.Db.Database.IsSqlServer())
            {
                changed = await candidate.ExecuteUpdateAsync(
                    update => update.SetProperty(
                        request => request.AssignedCoordinatorId,
                        (int?)coordinatorId),
                    cancellationToken);
            }
            else
            {
                // ExecuteUpdate bypasses SaveChanges
                // and the SQLite version helper.
                var nextVersion = RandomNumberGenerator.GetBytes(8);

                changed = await candidate.ExecuteUpdateAsync(
                    update => update
                        .SetProperty(
                            request => request.AssignedCoordinatorId,
                            (int?)coordinatorId)
                        .SetProperty(
                            request => request.Version,
                            nextVersion),
                    cancellationToken);
            }

            var stored = await RequestAsync(
                scope,
                id,
                cancellationToken);

            if (stored is null)
            {
                throw new CommandException(
                    404,
                    "request_not_found",
                    "The request was not found.");
            }

            if (changed == 1)
            {
                // Claiming changes assignment and rowversion,
                // not the commercial revision.
                return stored;
            }

            if (stored.CooperativeId != cooperativeId ||
                (stored.AssignedCoordinatorId.HasValue &&
                 stored.AssignedCoordinatorId != coordinatorId))
            {
                throw new CommandException(
                    403,
                    "forbidden",
                    "Access denied.");
            }

            if (!stored.Version.AsSpan().SequenceEqual(expectedVersion))
            {
                throw new CommandException(
                    412,
                    "stale_version",
                    "The request changed. Reload it before claiming.");
            }

            throw new CommandException(
                409,
                "request_not_claimable",
                "Only an Open, unassigned request can be claimed.");
        }

        private static RequestFacts Facts(BuyerRequest request)
        {
            return new RequestFacts(
                request.Id,
                request.CooperativeId,
                request.BuyerId,
                request.AssignedCoordinatorId,
                request.CropId,
                request.GradeId,
                request.RequestedG,
                request.Destination,
                request.DeliveryStartUtc,
                request.DeliveryEndUtc,
                request.StorageFrom,
                request.StorageUntil,
                request.Status,
                request.Revision,
                request.Version);
        }
    }
}