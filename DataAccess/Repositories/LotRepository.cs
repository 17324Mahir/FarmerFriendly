using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace HarvestBridge.DAL.Repositories
{
    public class LotRepository : ILotRepository
    {
        // Read one extra row to detect whether another page exists.
        private const int MaxReadCount = 51;

        private readonly HarvestBridgeDbContext _context;

        public LotRepository(HarvestBridgeDbContext context)
        {
            _context = context;
        }

        public async Task<List<ActiveCropReadModel>> ListActiveCropsWithGradesAsync(
            CancellationToken cancellationToken = default)
        {
            var crops = await _context.Crops
                .AsNoTracking()
                .Where(crop => crop.IsActive)
                .OrderBy(crop => crop.Name)
                .ThenBy(crop => crop.Id)
                .ToArrayAsync(cancellationToken);
            var cropIds = crops.Select(crop => crop.Id).ToArray();
            var grades = await _context.Grades
                .AsNoTracking()
                .Where(grade => grade.IsActive && cropIds.Contains(grade.CropId))
                .OrderBy(grade => grade.Code)
                .ThenBy(grade => grade.Id)
                .ToArrayAsync(cancellationToken);

            return crops.Select(crop => new ActiveCropReadModel(
                crop.Id,
                crop.Name,
                grades.Where(grade => grade.CropId == crop.Id)
                    .Select(grade => new ActiveGradeReadModel(grade.Id, grade.Code))
                    .ToArray()))
                .ToList();
        }

        public Task<Crop?> FindCropAsync(
            long cropId,
            CancellationToken cancellationToken = default)
        {
            return _context.Crops
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    crop => crop.Id == cropId,
                    cancellationToken);
        }

        public Task<Grade?> FindGradeAsync(
            long gradeId,
            CancellationToken cancellationToken = default)
        {
            return _context.Grades
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    grade => grade.Id == gradeId,
                    cancellationToken);
        }

        public Task<Lot?> FindLotAsync(
            int cooperativeId,
            long lotId,
            CancellationToken cancellationToken = default)
        {
            IQueryable<Lot> query = _context.Lots.Where(
                lot => lot.CooperativeId == cooperativeId && lot.Id == lotId);

            // Owner commands already have a transaction from ICommandRunner.
            // Lock the lot before authorizing/replaying so competing writers
            // do not both take shared locks and then try to upgrade them.
            if (_context.Database.CurrentTransaction is not null &&
                _context.Database.IsSqlServer())
            {
                var entity = _context.Model.FindEntityType(typeof(Lot))!;

                var table = _context.GetService<ISqlGenerationHelper>()
                    .DelimitIdentifier(
                        entity.GetTableName()!,
                        entity.GetSchema());

                var statement =
                    $"SELECT * FROM {table} WITH (UPDLOCK,HOLDLOCK) " +
                    "WHERE [CooperativeId] = {0} AND [Id] = {1}";

                query = _context.Lots.FromSqlRaw(
                    statement,
                    cooperativeId,
                    lotId);
            }

            return query
                .Include(lot => lot.Grade)
                .ThenInclude(grade => grade!.Crop)
                .Include(lot => lot.Farmer)
                .AsTracking()
                .SingleOrDefaultAsync(cancellationToken);
        }

        public Task<long> RestorableGramsAsync(
            long lotId,
            CancellationToken cancellationToken = default)
        {
            return _context.LotAllocations
                .Where(a => a.LotId == lotId && (a.State == "Reserved" || a.State == "Collected"))
                .SumAsync(a => a.AllocatedG, cancellationToken);
        }

        public Task<List<Lot>> ListPublishedLotsAsync(
            int cooperativeId,
            long? cropId,
            long? gradeId,
            DateTime? pickupFromUtc,
            DateTime? pickupUntilUtc,
            DateTime? afterPickupStartUtc,
            long? afterLotId,
            int count,
            CancellationToken cancellationToken = default)
        {
            ValidateCount(count);

            ValidateUtc(pickupFromUtc, nameof(pickupFromUtc));
            ValidateUtc(pickupUntilUtc, nameof(pickupUntilUtc));
            ValidateUtc(afterPickupStartUtc, nameof(afterPickupStartUtc));

            if (pickupFromUtc.HasValue &&
                pickupUntilUtc.HasValue &&
                pickupFromUtc.Value >= pickupUntilUtc.Value)
            {
                throw new ArgumentException(
                    "Pickup until must be after pickup from.");
            }

            if (afterPickupStartUtc.HasValue != afterLotId.HasValue)
            {
                throw new ArgumentException(
                    "Supply both catalogue cursor values together.");
            }

            if (afterLotId.HasValue && afterLotId.Value <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(afterLotId),
                    "The catalogue cursor must contain a positive lot ID.");
            }

            IQueryable<Lot> query = LotsWithDetails()
                .AsNoTracking()
                .Where(lot =>
                    lot.CooperativeId == cooperativeId &&
                    lot.PublicationState == "Published" &&
                    lot.AvailableG > 0);

            if (cropId.HasValue)
            {
                query = query.Where(
                    lot => lot.CropId == cropId.Value);
            }

            if (gradeId.HasValue)
            {
                query = query.Where(
                    lot => lot.GradeId == gradeId.Value);
            }

            // Include lots whose pickup windows overlap the requested period.
            if (pickupFromUtc.HasValue)
            {
                query = query.Where(
                    lot => lot.PickupEndUtc > pickupFromUtc.Value);
            }

            if (pickupUntilUtc.HasValue)
            {
                query = query.Where(
                    lot => lot.PickupStartUtc < pickupUntilUtc.Value);
            }

            if (afterPickupStartUtc.HasValue && afterLotId.HasValue)
            {
                var lastPickupStart = afterPickupStartUtc.Value;
                var lastLotId = afterLotId.Value;

                query = query.Where(lot =>
                    lot.PickupStartUtc > lastPickupStart ||
                    (lot.PickupStartUtc == lastPickupStart &&
                     lot.Id > lastLotId));
            }

            return query
                .OrderBy(lot => lot.PickupStartUtc)
                .ThenBy(lot => lot.Id)
                .Take(count)
                .ToListAsync(cancellationToken);
        }

        public Task<List<Lot>> ListFarmerLotsAsync(
            int cooperativeId,
            int farmerId,
            long afterLotId,
            int count,
            CancellationToken cancellationToken = default)
        {
            ValidateCount(count);

            if (afterLotId < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(afterLotId),
                    "Use zero for the first page or a positive lot ID.");
            }

            return LotsWithDetails()
                .AsNoTracking()
                .Where(lot =>
                    lot.CooperativeId == cooperativeId &&
                    lot.FarmerId == farmerId &&
                    lot.Id > afterLotId)
                .OrderBy(lot => lot.Id)
                .Take(count)
                .ToListAsync(cancellationToken);
        }

        public void AddLot(Lot lot)
        {
            _context.Lots.Add(lot);
        }

        public Task<int> SaveChangesAsync(
            CancellationToken cancellationToken = default)
        {
            return _context.SaveChangesAsync(cancellationToken);
        }

        private IQueryable<Lot> LotsWithDetails()
        {
            return _context.Lots
                .Include(lot => lot.Grade)
                .ThenInclude(grade => grade!.Crop)
                .Include(lot => lot.Farmer);
        }

        private static void ValidateCount(int count)
        {
            if (count < 1 || count > MaxReadCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(count),
                    "Request between 1 and 51 rows.");
            }
        }

        private static void ValidateUtc(
            DateTime? value,
            string parameterName)
        {
            if (value.HasValue &&
                value.Value.Kind != DateTimeKind.Utc)
            {
                throw new ArgumentException(
                    "Use a UTC timestamp.",
                    parameterName);
            }
        }
    }
}
