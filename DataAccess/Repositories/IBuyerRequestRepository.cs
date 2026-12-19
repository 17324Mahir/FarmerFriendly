using HarvestBridge.DAL.Model;

namespace HarvestBridge.DAL.Repositories
{
    public interface IBuyerRequestRepository
    {
        Task<BuyerRequest?> ReadAsync(
            long id,
            CancellationToken cancellationToken);

        Task<BuyerRequest?> LockAsync(
            long id,
            CancellationToken cancellationToken);

        Task<List<BuyerRequest>> ListBuyerAsync(
            int cooperativeId,
            int buyerId,
            long afterId,
            int take,
            CancellationToken cancellationToken);

        Task<List<BuyerRequest>> ListCoordinatorAsync(
            int cooperativeId,
            int coordinatorId,
            long afterId,
            int take,
            CancellationToken cancellationToken);

        Task<Crop?> ReadCropAsync(
            long id,
            CancellationToken cancellationToken);

        Task<Grade?> ReadGradeAsync(
            long id,
            CancellationToken cancellationToken);

        Task<List<Lot>> ReadLotsAsync(
            IReadOnlyCollection<long> ids,
            CancellationToken cancellationToken);

        Task<List<RequestLotRef>> ReadReferencesAsync(
            IReadOnlyCollection<long> requestIds,
            CancellationToken cancellationToken);

        Task ReplaceReferencesAsync(
            long requestId,
            IReadOnlyCollection<long> lotIds,
            CancellationToken cancellationToken);

        void Add(BuyerRequest request);

        Task SaveChangesAsync(CancellationToken cancellationToken);
    }
}