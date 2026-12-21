
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using System.Runtime.CompilerServices;

namespace HarvestBridge.DAL.Repositories;

public sealed partial class LogisticsRepository
{
    private readonly Dictionary<(Type Type, long Id), object> locked = new();
    private Guid? transactionId;

    public LogisticsRepository(HarvestBridgeDbContext db)
    {
        Db = db;
    }

    private HarvestBridgeDbContext Db { get; }

    public void RequireScope(HarvestBridgeDbContext caller)
    {
        RequireContext(caller);
        RequireTransaction();
    }

    public void RequireContext(HarvestBridgeDbContext caller)
    {
        if (!ReferenceEquals(Db, caller))
            throw new InvalidOperationException(
                "Logistics must use the caller's DbContext and open transaction.");
    }

    public Task<Trip?> LockTripAsync(long id, CancellationToken ct)
        => LockAsync<Trip>(id, ct);

    public Task<Provider?> LockProviderAsync(long id, CancellationToken ct)
        => LockAsync<Provider>(id, ct);

    public Task<BayDay?> LockDayAsync(long id, CancellationToken ct)
        => LockAsync<BayDay>(id, ct);

    public Task<StorageBay?> LockBayAsync(long id, CancellationToken ct)
        => LockAsync<StorageBay>(id, ct);

    public Task<Vehicle?> LockVehicleAsync(long id, CancellationToken ct)
        => LockAsync<Vehicle>(id, ct);

    public Task<TrackingSession?> LockSessionAsync(long id, CancellationToken ct)
        => LockAsync<TrackingSession>(id, ct);

    private async Task<T?> LockAsync<T>(long id, CancellationToken ct)
        where T : class
    {
        RequireTransaction();

        if (id <= 0)
            return null;

        var key = (typeof(T), id);

        if (locked.TryGetValue(key, out var held) &&
            Db.Entry(held).State != EntityState.Detached)
        {
            return (T)held;
        }

        T? fresh;

        if (Db.Database.IsSqlServer())
        {
            var entity = Db.Model.FindEntityType(typeof(T))
                ?? throw new InvalidOperationException(
                    "The Logistics resource is not mapped.");

            var table = Db.GetService<ISqlGenerationHelper>()
                .DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());

            // Only EF-controlled table metadata enters this SQL.
            // The resource ID is parameterized.
            var sql = FormattableStringFactory.Create(
                $"SELECT * FROM {table} WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {{0}}",
                id);

            fresh = await Db.Set<T>()
                .FromSqlInterpolated(sql)
                .AsNoTracking()
                .SingleOrDefaultAsync(ct);
        }
        else
        {
            fresh = await Db.Set<T>()
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    row => Microsoft.EntityFrameworkCore.EF
                        .Property<long>(row, "Id") == id,
                    ct);
        }

        if (fresh is null)
            return null;

        var tracked = Db.ChangeTracker.Entries<T>()
            .SingleOrDefault(entry =>
                (long)entry.Property("Id").CurrentValue! == id);

        if (tracked is null)
        {
            Db.Attach(fresh);
        }
        else
        {
            if (tracked.State != EntityState.Unchanged)
            {
                throw new InvalidOperationException(
                    "Acquire a Logistics resource lock before changing that resource.");
            }

            tracked.CurrentValues.SetValues(fresh);
            tracked.OriginalValues.SetValues(fresh);
            fresh = tracked.Entity;
        }

        locked[key] = fresh;
        return fresh;
    }

    private void RequireTransaction()
    {
        var transaction = Db.Database.CurrentTransaction
            ?? throw new InvalidOperationException(
                "Logistics operations require the caller's open transaction.");

        if (transactionId == transaction.TransactionId)
            return;

        transactionId = transaction.TransactionId;
        locked.Clear();
    }
}
