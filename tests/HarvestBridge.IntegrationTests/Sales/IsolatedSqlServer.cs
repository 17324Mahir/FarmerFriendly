using System.Data.Common;
using System.Text.RegularExpressions;
using HarvestBridge.Api.Platform.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace HarvestBridge.IntegrationTests.Sales;

internal sealed class SalesTestDbContext(DbContextOptions<SalesTestDbContext> options, IsolatedSqlServer sandbox)
    : HarvestBridgeDbContext(options)
{
    public string TestSchema => sandbox.Schema;

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.HasDefaultSchema(TestSchema);
        foreach (var entity in model.Model.GetEntityTypes()) entity.SetSchema(TestSchema);
    }
}

internal sealed class TestSchemaCacheKey : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) =>
        (context.GetType(), ((SalesTestDbContext)context).TestSchema, designTime);
}

internal sealed class FixtureSqlNames(string schema) : DbCommandInterceptor
{
    // Fixture writes use literal test table names and SQL parameters for all values. Qualify
    // those known names in both raw DDL/DML and EF SqlQuery. The application uses mapped tables.
    private static readonly Regex FixtureTable = new(@"\b(FixtureResources|FixtureBookings|FixtureCancellations|FixtureStorageBookings)\b");
    private static readonly Regex ApplicationSchema = new(
        @"(?:\[|\b)(?:identity|sales|market|logistics|tracking|settlement|dbo)\]?\s*\.\s*\[?\w",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static void Check(string sql)
    {
        if (ApplicationSchema.IsMatch(sql))
            throw new InvalidOperationException("The fixture attempted to use a non-test schema.");
    }

    public override DbCommand CommandInitialized(CommandEndEventData eventData, DbCommand result)
    {
        Check(result.CommandText);
        result.CommandText = FixtureTable.Replace(result.CommandText, $"[{schema}].[$1]");
        return result;
    }
}

internal sealed class IsolatedSqlServer(string connectionString)
{
    internal const string Variable = "HARVESTBRIDGE_TEST_SQLSERVER";
    public string Schema { get; } = "hbtest_" + Guid.NewGuid().ToString("N");
    private bool owned;

    public void Configure(DbContextOptionsBuilder options) => options.UseSqlServer(connectionString)
        .ReplaceService<IModelCacheKeyFactory, TestSchemaCacheKey>().AddInterceptors(new FixtureSqlNames(Schema));

    public async Task Create(SalesTestDbContext db)
    {
        var catalog = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        if (string.IsNullOrWhiteSpace(catalog) || new[] { "master", "model", "msdb", "tempdb" }.Contains(catalog, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Supply an existing user database for isolated SQL tests.");
        if (db.Model.GetEntityTypes().Any(type => type.GetSchema() != Schema))
            throw new InvalidOperationException("A mapped entity points outside the generated test schema.");
        FixtureSqlNames.Check(db.Database.GenerateCreateScript());
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        // A GUID collision fails CREATE SCHEMA and therefore never marks an existing schema owned.
        await using var create = new SqlCommand($"CREATE SCHEMA [{Schema}]", connection);
        await create.ExecuteNonQueryAsync();
        owned = true;
        await db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
    }

    public async Task CleanUp()
    {
        if (!owned) return;
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var drop = new SqlCommand("""
            DECLARE @statements nvarchar(max) = N'';
            SELECT @statements += N'ALTER TABLE ' + QUOTENAME(@schema) + N'.' + QUOTENAME(t.name)
                + N' DROP CONSTRAINT ' + QUOTENAME(f.name) + N';'
            FROM sys.foreign_keys f JOIN sys.tables t ON f.parent_object_id=t.object_id
            WHERE t.schema_id=SCHEMA_ID(@schema);
            EXEC sys.sp_executesql @statements;
            SET @statements=N'';
            SELECT @statements += N'DROP TABLE ' + QUOTENAME(@schema) + N'.' + QUOTENAME(t.name) + N';'
            FROM sys.tables t WHERE t.schema_id=SCHEMA_ID(@schema);
            EXEC sys.sp_executesql @statements;
            SET @statements=N'DROP SCHEMA ' + QUOTENAME(@schema);
            EXEC sys.sp_executesql @statements;
            """, connection);
        drop.Parameters.Add("@schema", System.Data.SqlDbType.NVarChar, 128).Value = Schema;
        await drop.ExecuteNonQueryAsync();
        owned = false;
    }
}
