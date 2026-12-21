using HarvestBridge.BLL.Services.Identity.Provisioning;
using HarvestBridge.BLL.Services.Logistics;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Logistics;

public sealed class ProviderStaffProvisioningTests
{
    [Theory]
    [InlineData(101, "TransportOperator", 1L)]
    [InlineData(102, "StorageOperator", 3L)]
    [InlineData(103, "Driver", 2L)]
    public async Task Verified_matching_roles_join_the_provider_in_the_callers_transaction(int userId, string role, long providerId)
    {
        await using var fixture = await ProvisioningDatabase.OpenAsync();

        await using (var transaction = await fixture.Db.Database.BeginTransactionAsync())
        {
            var adapter = new ProviderStaffProvisioning();

            await adapter.AssignAsync(fixture.Db, 1, providerId, userId, role, CancellationToken.None);
            await adapter.AssignAsync(fixture.Db, 1, providerId, userId, role, CancellationToken.None);

            await fixture.Db.SaveChangesAsync();
            Assert.Equal(1, await fixture.Db.ProviderStaff.CountAsync());

            await transaction.RollbackAsync();
        }

        fixture.Db.ChangeTracker.Clear();
        Assert.Equal(0, await fixture.Db.ProviderStaff.CountAsync());
    }

    [Theory]
    [InlineData(101, "TransportOperator", 3L, 1)]
    [InlineData(102, "StorageOperator", 1L, 1)]
    [InlineData(103, "Driver", 4L, 1)]
    [InlineData(104, "Buyer", 1L, 1)]
    [InlineData(104, "TransportOperator", 1L, 1)]
    [InlineData(101, "TransportOperator", 1L, 2)]
    [InlineData(101, "TransportOperator", 999L, 1)]
    public async Task Wrong_provider_kind_role_or_cooperative_creates_no_membership(
        int userId, string role, long providerId, int cooperativeId)
    {
        await using var fixture = await ProvisioningDatabase.OpenAsync();
        await using var transaction = await fixture.Db.Database.BeginTransactionAsync();

        var adapter = new ProviderStaffProvisioning();

        await Assert.ThrowsAsync<ProvisioningException>(() => adapter.AssignAsync(
            fixture.Db, cooperativeId, providerId, userId, role, CancellationToken.None));

        Assert.Empty(fixture.Db.ProviderStaff.Local);
        Assert.Equal(0, await fixture.Db.ProviderStaff.CountAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Inactive_provider_or_participant_cannot_receive_membership(bool deactivateProvider)
    {
        await using var fixture = await ProvisioningDatabase.OpenAsync();

        if (deactivateProvider)
            (await fixture.Db.Providers.SingleAsync(p => p.Id == 1)).IsActive = false;
        else
            (await fixture.Db.Users.SingleAsync(u => u.Id == 101)).IsActive = false;

        await fixture.Db.SaveChangesAsync();

        await using var transaction = await fixture.Db.Database.BeginTransactionAsync();

        await Assert.ThrowsAsync<ProvisioningException>(() => new ProviderStaffProvisioning().AssignAsync(
            fixture.Db, 1, 1, 101, ParticipantRoles.TransportOperator, CancellationToken.None));

        Assert.Equal(0, await fixture.Db.ProviderStaff.CountAsync());
    }

    [Fact]
    public async Task Provisioning_adapter_cannot_start_or_commit_its_own_transaction()
    {
        await using var fixture = await ProvisioningDatabase.OpenAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => new ProviderStaffProvisioning().AssignAsync(
            fixture.Db, 1, 1, 101, ParticipantRoles.TransportOperator, CancellationToken.None));

        Assert.Equal(0, await fixture.Db.ProviderStaff.CountAsync());
    }

    private sealed class ProvisioningDatabase : IAsyncDisposable
    {
        private readonly SqliteConnection connection;

        private ProvisioningDatabase(SqliteConnection connection)
        {
            this.connection = connection;
            Db = new HarvestBridgeDbContext(new DbContextOptionsBuilder<HarvestBridgeDbContext>()
                .UseSqlite(connection).Options);
        }

        internal HarvestBridgeDbContext Db { get; }

        internal static async Task<ProvisioningDatabase> OpenAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
            await connection.OpenAsync();

            var fixture = new ProvisioningDatabase(connection);
            await fixture.Db.Database.EnsureCreatedAsync();

            foreach (var (userId, roleId) in new[] { (101, 4), (102, 5), (103, 6), (104, 2) })
            {
                var email = userId + "@provider-provisioning.example.test";

                fixture.Db.Users.Add(new ApplicationUser
                {
                    Id = userId,
                    DisplayName = "Provider fixture " + userId,
                    Email = email,
                    UserName = email,
                    NormalizedEmail = email.ToUpperInvariant(),
                    NormalizedUserName = email.ToUpperInvariant(),
                    EmailConfirmed = true
                });

                fixture.Db.UserRoles.Add(new IdentityUserRole<int>
                {
                    UserId = userId,
                    RoleId = roleId
                });
            }

            await fixture.Db.SaveChangesAsync();
            return fixture;
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}