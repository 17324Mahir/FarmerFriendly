
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.DAL;

public static class DependencyInjection
{
    public static IServiceCollection AddDataAccess(
        this IServiceCollection services,
        string? connectionString)
    {
        services.AddDbContext<HarvestBridgeDbContext>(options =>
        {
            options.UseSqlServer(connectionString);

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                options.AddInterceptors(new MissingDatabaseConnection());
            }
        });

        services.AddHealthChecks()
            .AddDbContextCheck<HarvestBridgeDbContext>(
                name: "database_schema",
                customTestQuery: DatabaseReadiness.CheckAsync);

        services.AddScoped<ICommandRunner, CommandRunner>();
        services.AddScoped<AccountRepository>();
        services.AddScoped<SalesRepository>();
        services.AddScoped<SettlementRepository>();
        services.AddScoped<ILotRepository, LotRepository>();
        services.AddScoped<IBuyerRequestRepository, BuyerRequestRepository>();
        services.AddScoped<LotAllocationRepository>();
        services.AddScoped<LogisticsRepository>();

        return services;
    }
}
