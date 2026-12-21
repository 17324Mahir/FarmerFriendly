using HarvestBridge.DAL.Model;

namespace HarvestBridge.DAL.Repositories
{
    public sealed record ActiveGradeReadModel(long GradeId, string Code);
    public sealed record ActiveCropReadModel(long CropId, string Name, IReadOnlyList<ActiveGradeReadModel> Grades);

    public interface ILotRepository
    {
        Task<List<ActiveCropReadModel>> ListActiveCropsWithGradesAsync(
            CancellationToken cancellationToken = default);

        Task<Crop?> FindCropAsync(
            long cropId,
            CancellationToken cancellationToken = default);

        Task<Grade?> FindGradeAsync(
            long gradeId,
            CancellationToken cancellationToken = default);

        Task<Lot?> FindLotAsync(
            int cooperativeId,
            long lotId,
            CancellationToken cancellationToken = default);

        Task<long> RestorableGramsAsync(
            long lotId,
            CancellationToken cancellationToken = default);

        // Catalogue listings: published lots with available stock.
        // Order by pickup start, then lot ID.
        // Supply both cursor values together, or both null for the first page.
        Task<List<Lot>> ListPublishedLotsAsync(
            int cooperativeId,
            long? cropId,
            long? gradeId,
            DateTime? pickupFromUtc,
            DateTime? pickupUntilUtc,
            DateTime? afterPickupStartUtc,
            long? afterLotId,
            int count,
            CancellationToken cancellationToken = default);

        // Farmer history includes published, sold-out and withdrawn lots.
        // Order by lot ID. Use afterLotId = 0 for the first page.
        Task<List<Lot>> ListFarmerLotsAsync(
            int cooperativeId,
            int farmerId,
            long afterLotId,
            int count,
            CancellationToken cancellationToken = default);

        void AddLot(Lot lot);

        Task<int> SaveChangesAsync(
            CancellationToken cancellationToken = default);
    }
}
