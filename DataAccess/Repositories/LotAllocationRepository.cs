
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace HarvestBridge.DAL.Repositories
{
    public class LotAllocationRepository
    {
        private readonly HarvestBridgeDbContext db;

        private readonly Dictionary<long, BuyerRequest> lockedRequests = new();
        private readonly Dictionary<long, Lot> lockedLots = new();

        private Guid? transactionId;

        public LotAllocationRepository(HarvestBridgeDbContext db)
        {
            this.db = db;
        }

        public void RequireContext(HarvestBridgeDbContext callerDb)
        {
            if (!ReferenceEquals(db, callerDb))
            {
                throw new InvalidOperationException(
                    "Marketplace must use the caller's DbContext and transaction.");
            }

            RequireTransaction();
        }

        public async Task LockRequestsAndLotsAsync(
            IReadOnlyList<long> requestIds,
            IReadOnlyList<long> lotIds,
            CancellationToken ct)
        {
            RequireTransaction();

            var requests = OrderedIds(requestIds);

            var newRequests = requests
                .Where(id => !lockedRequests.ContainsKey(id))
                .ToArray();

            if (newRequests.Length > 0 && lockedLots.Count > 0)
            {
                throw new InvalidOperationException(
                    "Lock all requests before locking lots.");
            }

            RequireAscending(newRequests, lockedRequests.Keys);

            foreach (var id in newRequests)
            {
                var query = db.Requests.Where(request => request.Id == id);

                if (db.Database.IsSqlServer())
                {
                    var statement =
                        $"SELECT * FROM {Table<BuyerRequest>()} " +
                        "WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {0}";

                    query = db.Requests.FromSqlRaw(statement, id);
                }

                var fresh = await query
                    .AsNoTracking()
                    .SingleOrDefaultAsync(ct)
                    ?? throw Missing("A source request no longer exists.");

                lockedRequests.Add(
                    id,
                    Refresh(fresh, request => request.Id == id));
            }

            await LockLotsAsync(lotIds, ct);
        }

        public async Task LockLotsAsync(
            IReadOnlyList<long> lotIds,
            CancellationToken ct)
        {
            RequireTransaction();

            var newLots = OrderedIds(lotIds)
                .Where(id => !lockedLots.ContainsKey(id))
                .ToArray();

            RequireAscending(newLots, lockedLots.Keys);

            foreach (var id in newLots)
            {
                var query = db.Lots.Where(lot => lot.Id == id);

                if (db.Database.IsSqlServer())
                {
                    var statement =
                        $"SELECT * FROM {Table<Lot>()} " +
                        "WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {0}";

                    query = db.Lots.FromSqlRaw(statement, id);
                }

                var fresh = await query
                    .AsNoTracking()
                    .SingleOrDefaultAsync(ct)
                    ?? throw Missing("A source lot no longer exists.");

                lockedLots.Add(
                    id,
                    Refresh(fresh, lot => lot.Id == id));
            }
        }

        public BuyerRequest LockedRequest(long id)
        {
            RequireTransaction();

            if (!lockedRequests.TryGetValue(id, out var request) ||
                db.Entry(request).State == EntityState.Detached)
            {
                throw new InvalidOperationException(
                    "Lock the source request before booking it.");
            }

            return request;
        }

        public Lot LockedLot(long id)
        {
            RequireTransaction();

            if (!lockedLots.TryGetValue(id, out var lot) ||
                db.Entry(lot).State == EntityState.Detached)
            {
                throw new InvalidOperationException(
                    "Lock the source lot before changing stock.");
            }

            return lot;
        }

        public Task<List<SalesOrder>> ReadOrdersAsync(
            long[] orderIds,
            CancellationToken ct)
        {
            RequireTransaction();

            return Orders()
                .Where(order => orderIds.Contains(order.Id))
                .ToListAsync(ct);
        }

        public Task<List<SalesOrder>> ReadOrdersForLinesAsync(
            long[] lineIds,
            CancellationToken ct)
        {
            RequireTransaction();

            return Orders()
                .Where(order =>
                    order.Lines.Any(line => lineIds.Contains(line.Id)))
                .ToListAsync(ct);
        }

        public Task<List<SalesOrder>> ReadPlanOrdersAsync(
            long planId,
            CancellationToken ct)
        {
            RequireTransaction();

            return Orders()
                .Where(order => order.PlanId == planId)
                .ToListAsync(ct);
        }

        public async Task<List<LotAllocation>> ReadAllocationsAsync(
            long[] lineIds,
            CancellationToken ct)
        {
            RequireTransaction();

            var rows = await db.LotAllocations
                .AsNoTracking()
                .Where(allocation =>
                    lineIds.Contains(allocation.OrderLineId))
                .OrderBy(allocation => allocation.OrderLineId)
                .ToListAsync(ct);

            // All callers first hold each allocation's lot lock.
            // Refresh a previously tracked snapshot without throwing away
            // pending work or bypassing EF concurrency checks.
            return rows.Select(row =>
                Refresh(
                    row,
                    allocation =>
                        allocation.OrderLineId == row.OrderLineId))
                .ToList();
        }

        public void Add(LotAllocation allocation)
        {
            RequireTransaction();

            db.LotAllocations.Add(allocation);
        }

        public Task<int> SaveChangesAsync(CancellationToken ct)
        {
            RequireTransaction();

            return db.SaveChangesAsync(ct);
        }

        private IQueryable<SalesOrder> Orders()
        {
            return db.Set<SalesOrder>()
                .AsNoTracking()
                .AsSplitQuery()
                .Include(order => order.Plan)
                .Include(order => order.QuoteVersion)
                    .ThenInclude(quote => quote.PlanRequest)
                .Include(order => order.QuoteVersion)
                    .ThenInclude(quote => quote.Acceptance)
                .Include(order => order.QuoteVersion)
                    .ThenInclude(quote => quote.Lines)
                .Include(order => order.Lines)
                    .ThenInclude(line => line.QuoteLine)
                    .ThenInclude(line => line.StorageDays);
        }

        private T Refresh<T>(
            T fresh,
            Func<T, bool> matches)
            where T : class
        {
            var entry = db.ChangeTracker.Entries<T>()
                .SingleOrDefault(candidate => matches(candidate.Entity));

            if (entry is null)
            {
                db.Attach(fresh);
                return fresh;
            }

            if (entry.State != EntityState.Unchanged)
            {
                throw new InvalidOperationException(
                    "Save pending changes before refreshing a locked Marketplace record.");
            }

            entry.CurrentValues.SetValues(fresh);
            entry.OriginalValues.SetValues(fresh);

            return entry.Entity;
        }

        private string Table<T>() where T : class
        {
            var entity = db.Model.FindEntityType(typeof(T))
                ?? throw new InvalidOperationException(
                    "Marketplace entity is not mapped.");

            // Only EF-owned, quoted identifiers enter the SQL text.
            // IDs stay parameters.
            return db.GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(
                    entity.GetTableName()!,
                    entity.GetSchema());
        }

        private void RequireTransaction()
        {
            var transaction = db.Database.CurrentTransaction
                ?? throw new InvalidOperationException(
                    "Marketplace allocation requires the caller's open transaction.");

            if (transactionId != transaction.TransactionId)
            {
                transactionId = transaction.TransactionId;

                lockedRequests.Clear();
                lockedLots.Clear();
            }
        }

        private static long[] OrderedIds(IReadOnlyList<long> ids)
        {
            if (ids.Any(id => id <= 0))
            {
                throw new CommandException(
                    409,
                    "invalid_booking",
                    "Resource IDs must be positive.");
            }

            return ids
                .Distinct()
                .OrderBy(id => id)
                .ToArray();
        }

        private static void RequireAscending(
            long[] newIds,
            IEnumerable<long> heldIds)
        {
            var held = heldIds.ToArray();

            if (newIds.Length > 0 &&
                held.Length > 0 &&
                newIds[0] < held.Max())
            {
                throw new InvalidOperationException(
                    "Acquire each resource class in ascending key order within the transaction.");
            }
        }

        private static CommandException Missing(string message)
        {
            return new CommandException(
                409,
                "source_unavailable",
                message);
        }
    }
}