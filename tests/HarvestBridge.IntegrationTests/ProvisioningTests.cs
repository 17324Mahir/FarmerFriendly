using HarvestBridge.Api.Platform.Identity;
using HarvestBridge.Api.Platform.Identity.Provisioning;
using HarvestBridge.Api.Platform.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests;

public sealed class ProvisioningTests
{
    private const string Password = "Test-staff-43!";

    [Fact]
    public async Task Coordinator_requires_database_permission_and_duplicate_cannot_add_another_role()
    {
        await using var app = new AccountApi();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();
        await db.Database.EnsureCreatedAsync();
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        var authority = false;
        connection.CreateFunction("IS_ROLEMEMBER", (string name) => authority && name == "HarvestBridgeProvisioner" ? 1 : 0);
        var provisioner = ActivatorUtilities.CreateInstance<ParticipantProvisioner>(scope.ServiceProvider);
        var account = new VerifiedParticipant(ParticipantRoles.Coordinator, "coordinator@example.test", "Coordinator", null);
        await Assert.ThrowsAsync<ProvisioningException>(() => provisioner.CreateAsync(account, Password));
        Assert.Empty(await db.Users.ToListAsync());
        authority = true;
        var id = await provisioner.CreateAsync(account, Password);
        await Assert.ThrowsAsync<ProvisioningException>(() => provisioner.CreateAsync(account, Password));
        var user = Assert.Single(await db.Users.ToListAsync());
        Assert.Equal(id, user.Id);
        Assert.True(user.EmailConfirmed);
        var roles = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().GetRolesAsync(user);
        Assert.Equal(ParticipantRoles.Coordinator, Assert.Single(roles));
    }

    [Theory]
    [InlineData("Driver")]
    [InlineData("TransportOperator")]
    [InlineData("StorageOperator")]
    public async Task Provider_accounts_roll_back_when_logistics_cannot_attach_membership(string role)
    {
        await using var baseApp = new AccountApi();
        var membership = new TestProviderStaff();
        await using var app = baseApp.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<IProviderStaffProvisioning>(membership)));
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();
        await db.Database.EnsureCreatedAsync();
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        connection.CreateFunction("IS_ROLEMEMBER", (string name) => name == "db_owner" ? 1 : 0);
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE PilotStaff (ProviderId INTEGER, UserId INTEGER UNIQUE)");
        var provisioner = ActivatorUtilities.CreateInstance<ParticipantProvisioner>(scope.ServiceProvider);
        var account = new VerifiedParticipant(role, "staff@example.test", "Operator", 5);
        await Assert.ThrowsAsync<ProvisioningException>(() => provisioner.CreateAsync(account with { ProviderId = null }, Password));
        await Assert.ThrowsAsync<ProvisioningException>(() => provisioner.CreateAsync(account, Password));
        db.ChangeTracker.Clear();
        Assert.Empty(await db.Users.ToListAsync());
        Assert.Empty(await db.UserRoles.ToListAsync());
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM PilotStaff").SingleAsync());
        membership.Available = true;
        var id = await provisioner.CreateAsync(account, Password);
        Assert.Equal(id, await db.Database.SqlQueryRaw<int>("SELECT UserId AS Value FROM PilotStaff").SingleAsync());
    }

    private sealed class TestProviderStaff : IProviderStaffProvisioning
    {
        internal bool Available { get; set; }
        public async Task AssignAsync(HarvestBridgeDbContext db, int cooperativeId, long providerId, int userId,
            string role, CancellationToken ct)
        {
            Assert.NotNull(db.Database.CurrentTransaction);
            Assert.Equal(Cooperative.PilotId, cooperativeId);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO PilotStaff (ProviderId,UserId) VALUES ({providerId},{userId})", ct);
            if (!Available) throw new ProvisioningException("Provider membership could not be created.");
        }
    }
}
