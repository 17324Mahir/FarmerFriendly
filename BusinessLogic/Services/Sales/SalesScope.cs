using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.BLL.Services.Sales;

public sealed class SalesScope(HarvestBridgeDbContext db, IServiceProvider services, SalesRepository repository)
{
    public HarvestBridgeDbContext Db { get; } = db;

    internal SalesRepository Repository { get; } = repository;

    public T? TryPort<T>() where T : class => services.GetService<T>();

    public T Port<T>() where T : class => TryPort<T>() ??
        throw new SalesError(503, "module_unavailable", "A required module is not connected.");

    public async Task<SalesPlan> LockPlan(long id, CancellationToken ct) =>
        await Repository.LockPlanAsync(id, ct) ?? throw new SalesError(404, "not_found", "Plan not found.");

    public void TouchPlan(SalesPlan plan) => Repository.TouchPlan(plan);
}
