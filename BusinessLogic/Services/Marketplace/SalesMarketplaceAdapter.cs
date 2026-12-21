using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Marketplace
{
    public class SalesMarketplaceAdapter : ISalesMarketplace
    {
        private static SalesMarketplaceRepository Data(SalesScope scope) => new(scope.Db);

        public async Task<RequestFacts?> RequestAsync(
            SalesScope scope,
            long id,
            CancellationToken cancellationToken)
        {
            var request = await Data(scope).FindRequestAsync(id, cancellationToken);

            return request is null ? null : Facts(request);
        }

        public async Task<LotFacts?> LotAsync(
            SalesScope scope,
            long id,
            CancellationToken cancellationToken)
        {
            var lot = await Data(scope).FindLotWithFarmerAsync(id, cancellationToken);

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
            if (!Data(scope).HasActiveTransaction)
            {
                throw new InvalidOperationException(
                    "A request claim must use the caller's transaction.");
            }

            var claimed = await Data(scope).TryClaimRequestAsync(
                id, cooperativeId, coordinatorId, expectedVersion, cancellationToken);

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

            if (claimed)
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
