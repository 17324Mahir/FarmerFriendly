using HarvestBridge.Api.Platform.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace HarvestBridge.Api.Modules.Sales;

public sealed class SalesScope(HarvestBridgeDbContext db, IServiceProvider services)
{
    public HarvestBridgeDbContext Db { get; } = db;

    public T? TryPort<T>() where T : class => services.GetService<T>();

    public T Port<T>() where T : class => TryPort<T>() ??
        throw new SalesError(503, "module_unavailable", "A required module is not connected.");

    public async Task<SalesPlan> LockPlan(long id, CancellationToken ct)
    {
        if (Db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("A plan lock requires an open command transaction.");
        var plans = Db.Set<SalesPlan>();
        var query = plans.Where(p => p.Id == id);
        if (Db.Database.IsSqlServer())
        {
            var entity = Db.Model.FindEntityType(typeof(SalesPlan))!;
            var table = Db.GetService<ISqlGenerationHelper>().DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
            // Only the EF-mapped, quoted table name is interpolated. The resource ID is a SQL parameter.
            var statement = $"SELECT * FROM {table} WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {{0}}";
            query = plans.FromSqlRaw(statement, id);
        }
        return await query.SingleOrDefaultAsync(ct) ?? throw new SalesError(404, "not_found", "Plan not found.");
    }

    public void TouchPlan(SalesPlan plan) => Db.Entry(plan).Property(p => p.State).IsModified = true;
}
