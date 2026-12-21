
using HarvestBridge.BLL.Services.Identity;
using HarvestBridge.BLL.Services.Identity.Provisioning;
using HarvestBridge.BLL.Services.Logistics;
using HarvestBridge.BLL.Services.Tracking;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.BLL.Services.Settlement;
using HarvestBridge.DAL;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HarvestBridge.BLL;

public static class DependencyInjection
{
    public static IServiceCollection AddBusinessLogic(
        this IServiceCollection services,
        string? connectionString)
    {
        services.AddDataAccess(connectionString);

        services.AddIdentity<ApplicationUser, IdentityRole<int>>(options =>
        {
            options.Stores.SchemaVersion = IdentitySchemaVersions.Version2;
            options.User.RequireUniqueEmail = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
        })
            .AddEntityFrameworkStores<HarvestBridgeDbContext>()
            .AddClaimsPrincipalFactory<ActorClaimsFactory>();

        services.AddScoped<AccountService>();
        services.AddScoped<AdminParticipantService>();
        services.AddScoped<ParticipantProvisioner>();
        services.AddScoped<SalesScope>();
        services.AddScoped<PlanningService>();
        services.AddScoped<OrdersService>();

        services.AddScoped<ILotService, LotService>();
        services.AddScoped<IBuyerRequestService, BuyerRequestService>();
        services.AddScoped<ISalesMarketplace, SalesMarketplaceAdapter>();
        services.AddScoped<IMarketplaceOrderAllocation, MarketplaceOrderAllocation>();
        services.AddScoped<IMarketplaceCustody, MarketplaceCustody>();

        services.TryAddSingleton<TimeProvider>(TimeProvider.System);
        services.AddScoped<ITripCoordinatorAssignment, TripCoordinatorAssignment>();
        services.AddScoped<ILogisticsCapacityService, LogisticsCapacityService>();
        services.AddScoped<IProviderStaffProvisioning, ProviderStaffProvisioning>();
        services.AddScoped<ISalesLogistics, SalesLogisticsAdapter>();
        services.AddScoped<ILogisticsOrderAllocation, LogisticsOrderAllocation>();
        services.AddScoped<ISettlementShipmentEvidence, LogisticsShipmentEvidence>();
        services.AddScoped<IMarketplaceCustodyEvidence, LogisticsMarketplaceEvidence>();
        services.AddScoped<HandlingService>();
        services.AddScoped<TripLifecycleService>();
        services.AddScoped<ITrackingService, TrackingService>();

        services.AddSalesHandoffs();
        services.AddSettlement();

        return services;
    }
}
