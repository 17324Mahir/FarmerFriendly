using System.Net;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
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

        var settlement = db.Database.GetMigrations().Single(id => id.EndsWith("_Settlement", StringComparison.Ordinal));
        await db.GetService<IMigrator>().MigrateAsync(settlement);
        await AssertReadiness(HttpStatusCode.ServiceUnavailable);
        await db.Database.MigrateAsync();
        await db.Database.MigrateAsync();
        await AssertReadiness(HttpStatusCode.OK);
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());

        var grade = await db.Grades.Include(g => g.Crop).SingleAsync(g => g.Id == 2);
        Assert.Equal("A", grade.Code);
        Assert.Equal(1L, grade.CropId);
        Assert.Equal("Tomatoes", grade.Crop!.Name);
        Assert.True(grade.IsActive && grade.Crop.IsActive);
        Assert.False(await db.Lots.AnyAsync());
        Assert.False(await db.Requests.AnyAsync());
        Assert.Equal(5, await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value] FROM sys.foreign_keys
            WHERE is_disabled = 0 AND is_not_trusted = 0 AND delete_referential_action = 0
            AND name IN ('FK_PlanRequests_Requests_RequestId', 'FK_Orders_Requests_RequestId',
                'FK_QuoteLines_Lots_LotId', 'FK_QuoteLines_Grades_CropId_GradeId',
                'FK_LotAllocations_OrderLines_OrderLineId')
            """).SingleAsync());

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
