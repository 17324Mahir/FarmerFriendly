using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace HarvestBridge.DAL.Repositories
{
    public class BuyerRequestRepository : IBuyerRequestRepository
    {
        private readonly HarvestBridgeDbContext _db;

        public BuyerRequestRepository(HarvestBridgeDbContext db)
        {
            _db = db;
        }

        public Task<BuyerRequest?> ReadAsync(
            long id,
            CancellationToken cancellationToken)
        {
            return ReadQuery().SingleOrDefaultAsync(
                request => request.Id == id,
                cancellationToken);
        }

        public Task<BuyerRequest?> LockAsync(
            long id,
            CancellationToken cancellationToken)
        {
            RequireTransaction();

            if (_db.Database.IsSqlServer())
            {
                var entity =
                    _db.Model.FindEntityType(typeof(BuyerRequest))!;

                var table = _db.GetService<ISqlGenerationHelper>()
                    .DelimitIdentifier(
                        entity.GetTableName()!,
                        entity.GetSchema());

                // Take the final lock mode before reading. A keyless owner PATCH
                // must not hold U while a Sales claim holds S and tries to upgrade.
                var sql =
                    $"SELECT * FROM {table} WITH (XLOCK,HOLDLOCK) " +
                    "WHERE [Id] = {0}";

                return _db.Requests
                    .FromSqlRaw(sql, id)
                    .SingleOrDefaultAsync(cancellationToken);
            }

            return _db.Requests.SingleOrDefaultAsync(
                request => request.Id == id,
                cancellationToken);
        }

        public Task<List<BuyerRequest>> ListBuyerAsync(
            int cooperativeId,
            int buyerId,
            long afterId,
            int take,
            CancellationToken cancellationToken)
        {
            return ReadQuery()
                .Where(request =>
                    request.CooperativeId == cooperativeId &&
                    request.BuyerId == buyerId &&
                    request.Id > afterId)
                .OrderBy(request => request.Id)
                .Take(take)
                .ToListAsync(cancellationToken);
        }

        public Task<List<BuyerRequest>> ListCoordinatorAsync(
            int cooperativeId,
            int coordinatorId,
            long afterId,
            int take,
            CancellationToken cancellationToken)
        {
            return ReadQuery()
                .Where(request =>
                    request.CooperativeId == cooperativeId &&
                    request.Id > afterId &&
                    (request.AssignedCoordinatorId == coordinatorId ||
                        (request.AssignedCoordinatorId == null &&
                         request.Status == "Open")))
                .OrderBy(request => request.Id)
                .Take(take)
                .ToListAsync(cancellationToken);
        }

        public Task<Crop?> ReadCropAsync(
            long id,
            CancellationToken cancellationToken)
        {
            return _db.Crops
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    crop => crop.Id == id,
                    cancellationToken);
        }

        public Task<Grade?> ReadGradeAsync(
            long id,
            CancellationToken cancellationToken)
        {
            return _db.Grades
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    grade => grade.Id == id,
                    cancellationToken);
        }

        public Task<List<Lot>> ReadLotsAsync(
            IReadOnlyCollection<long> ids,
            CancellationToken cancellationToken)
        {
            return _db.Lots
                .AsNoTracking()
                .Where(lot => ids.Contains(lot.Id))
                .ToListAsync(cancellationToken);
        }

        public Task<List<RequestLotRef>> ReadReferencesAsync(
            IReadOnlyCollection<long> requestIds,
            CancellationToken cancellationToken)
        {
            return _db.RequestLotRefs
                .AsNoTracking()
                .Where(reference =>
                    requestIds.Contains(reference.RequestId))
                .Include(reference => reference.Lot!)
                    .ThenInclude(lot => lot.Farmer)
                .Include(reference => reference.Lot!)
                    .ThenInclude(lot => lot.Grade!)
                    .ThenInclude(grade => grade.Crop)
                .OrderBy(reference => reference.RequestId)
                .ThenBy(reference => reference.LotId)
                .ToListAsync(cancellationToken);
        }

        public async Task ReplaceReferencesAsync(
            long requestId,
            IReadOnlyCollection<long> lotIds,
            CancellationToken cancellationToken)
        {
            RequireTransaction();

            var existing = await _db.RequestLotRefs
                .Where(reference => reference.RequestId == requestId)
                .ToListAsync(cancellationToken);

            var requestedIds = lotIds.ToHashSet();

            var existingIds = existing
                .Select(reference => reference.LotId)
                .ToHashSet();

            _db.RequestLotRefs.RemoveRange(
                existing.Where(reference =>
                    !requestedIds.Contains(reference.LotId)));

            foreach (var lotId in requestedIds.Except(existingIds))
            {
                _db.RequestLotRefs.Add(new RequestLotRef
                {
                    RequestId = requestId,
                    LotId = lotId
                });
            }
        }

        public void Add(BuyerRequest request)
        {
            RequireTransaction();
            _db.Requests.Add(request);
        }

        public async Task SaveChangesAsync(
            CancellationToken cancellationToken)
        {
            RequireTransaction();
            await _db.SaveChangesAsync(cancellationToken);
        }

        private IQueryable<BuyerRequest> ReadQuery()
        {
            return _db.Requests
                .AsNoTracking()
                .Include(request => request.Grade!)
                    .ThenInclude(grade => grade.Crop);
        }

        private void RequireTransaction()
        {
            if (_db.Database.CurrentTransaction is null)
            {
                throw new InvalidOperationException(
                    "A request mutation must use the caller's transaction.");
            }
        }
    }
}