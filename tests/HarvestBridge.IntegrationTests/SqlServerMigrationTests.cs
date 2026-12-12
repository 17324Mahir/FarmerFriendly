using System.Net;
using HarvestBridge.Api.Platform.Identity;
using HarvestBridge.Api.Platform.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests;

internal sealed class MigrationDatabaseFactAttribute : FactAttribute
{
    internal const string Variable = "HARVESTBRIDGE_MIGRATION_TEST_SQLSERVER";

    public MigrationDatabaseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"Set {Variable} to an empty HarvestBridge_MigrationTest_ database.";
    }
}

public sealed class SqlServerMigrationTests
{
    [MigrationDatabaseFact]
    public async Task Initial_identity_upgrades_to_current_schema_and_preserves_an_account()
    {
        const string prefix = "HarvestBridge_MigrationTest_";
        var connection = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable(MigrationDatabaseFactAttribute.Variable)!);
        Assert.True(connection.InitialCatalog.StartsWith(prefix, StringComparison.Ordinal)
            && connection.InitialCatalog.Length > prefix.Length, $"Use a disposable user database named {prefix}<suffix>.");

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(
            builder => builder.UseSetting("ConnectionStrings:HarvestBridge", connection.ConnectionString));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();
        Assert.Equal(connection.InitialCatalog, db.Database.GetDbConnection().Database);
        Assert.Equal(1, await db.Database.SqlQuery<int>(
            $"SELECT HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'VIEW DEFINITION') AS [Value]").SingleAsync());
        Assert.Equal(0, await db.Database.SqlQuery<int>(
            $"SELECT COUNT(*) AS [Value] FROM sys.objects WHERE is_ms_shipped = 0 AND type IN ('U', 'V', 'P', 'SO')").SingleAsync());

        await AssertReadiness(HttpStatusCode.ServiceUnavailable);
        var identity = db.Database.GetMigrations().Single(id => id.EndsWith("_InitialIdentity", StringComparison.Ordinal));
        await db.GetService<IMigrator>().MigrateAsync(identity);
        await AssertReadiness(HttpStatusCode.ServiceUnavailable);

        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        const string email = "migration-fixture@example.test";
        var password = "Migration-fixture-" + Guid.NewGuid().ToString("N") + "!";
        var participant = new ApplicationUser { UserName = email, Email = email, DisplayName = "Migration fixture" };
        Assert.True((await users.CreateAsync(participant, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(participant, ParticipantRoles.Coordinator)).Succeeded);

        await db.Database.MigrateAsync();
        await db.Database.MigrateAsync();
        await AssertReadiness(HttpStatusCode.OK);
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());

        db.ChangeTracker.Clear();
        var migrated = Assert.IsType<ApplicationUser>(await users.FindByEmailAsync(email));
        Assert.Equal(participant.Id, migrated.Id);
        Assert.True(await users.CheckPasswordAsync(migrated, password));
        Assert.True(await users.IsInRoleAsync(migrated, ParticipantRoles.Coordinator));

        async Task AssertReadiness(HttpStatusCode expected)
        {
            using var response = await client.GetAsync("/api/v1/health/ready");
            Assert.Equal(expected, response.StatusCode);
        }
    }
}
