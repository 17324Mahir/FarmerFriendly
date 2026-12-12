using HarvestBridge.Api.Modules.Sales.Contracts;
using HarvestBridge.Api.Modules.Sales.Planning;
using HarvestBridge.Api.Modules.Settlement;
using HarvestBridge.Api.Platform.Identity;
using HarvestBridge.Api.Platform.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HarvestBridge.IntegrationTests.Sales;

internal sealed class SalesApi(string? testSqlServer = null, bool useRealSettlement = false) : AccountApi
{
    private readonly IsolatedSqlServer? sql = string.IsNullOrWhiteSpace(testSqlServer) ? null : new(testSqlServer);
    public const string Password = "Sales-fixture-42!";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            if (sql is not null)
            {
                services.RemoveAll<IDbContextOptionsConfiguration<HarvestBridgeDbContext>>();
                services.RemoveAll<HarvestBridgeDbContext>();
                services.AddSingleton(sql);
                services.AddDbContext<SalesTestDbContext>(sql.Configure);
                services.AddScoped<HarvestBridgeDbContext>(sp => sp.GetRequiredService<SalesTestDbContext>());
            }
            services.AddScoped<ISalesMarketplace, FixtureModules>();
            services.AddScoped<ISalesLogistics, FixtureModules>();
            services.AddScoped<IMarketplaceOrderAllocation, FixtureModules>();
            services.AddScoped<ILogisticsOrderAllocation, FixtureModules>();
            if (useRealSettlement)
            {
                services.AddSingleton<FixtureSettlementEvidence>();
                services.AddSingleton<ISettlementShipmentEvidence>(provider =>
                    provider.GetRequiredService<FixtureSettlementEvidence>());
            }
            else
                services.AddScoped<ISettlementOrders, FixtureModules>();
        });
    }

    public async Task Initialize()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();
        if (sql is null)
            await db.Database.EnsureCreatedAsync();
        else
            await sql.Create((SalesTestDbContext)db);

        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var accounts = new Dictionary<string, int>();
        foreach (var (label, role) in new[]
        {
            ("coordinator", ParticipantRoles.Coordinator), ("other-coordinator", ParticipantRoles.Coordinator),
            ("buyer-a", ParticipantRoles.Buyer), ("buyer-b", ParticipantRoles.Buyer),
            ("farm-1", ParticipantRoles.Farmer), ("farm-2", ParticipantRoles.Farmer), ("farm-3", ParticipantRoles.Farmer),
            ("transport", ParticipantRoles.TransportOperator), ("storage", ParticipantRoles.StorageOperator), ("driver", ParticipantRoles.Driver)
        })
        {
            var email = label + "@example.test";
            var user = new ApplicationUser { Email = email, UserName = email, DisplayName = label };
            Assert.True((await users.CreateAsync(user, Password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
            accounts.Add(label, user.Id);
        }
        await FixtureModules.Seed(db, accounts);
    }

    public override async ValueTask DisposeAsync()
    {
        try { await base.DisposeAsync(); }
        finally { if (sql is not null) await sql.CleanUp(); }
    }

    public Task<SalesBrowser> Browser(string? label = null) =>
        SalesBrowser.Open(this, label is null ? null : label + "@example.test", Password);

    public async Task<T> Inspect<T>(Func<HarvestBridgeDbContext, Task<T>> read)
    {
        await using var scope = Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>());
    }
}
