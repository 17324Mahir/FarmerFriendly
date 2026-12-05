using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Sales;

public sealed class TestSchemaTests
{
    [Fact]
    public void Each_SQL_test_model_and_create_script_target_only_its_fresh_schema()
    {
        const string connection = "Server=localhost;Database=HarnessVerification;Integrated Security=true";
        static (string Schema, string Script) Model()
        {
            var sandbox = new IsolatedSqlServer(connection);
            var options = new DbContextOptionsBuilder<SalesTestDbContext>();
            sandbox.Configure(options);
            using var context = new SalesTestDbContext(options.Options, sandbox);
            Assert.All(context.Model.GetEntityTypes(), e => Assert.Equal(sandbox.Schema, e.GetSchema()));
            var script = context.Database.GenerateCreateScript();
            FixtureSqlNames.Check(script);
            Assert.Contains($"CREATE TABLE [{sandbox.Schema}].[Users]", script);
            Assert.Contains($"CREATE TABLE [{sandbox.Schema}].[Plans]", script);
            return (sandbox.Schema, script);
        }
        var first = Model();
        var second = Model();
        Assert.NotEqual(first.Schema, second.Schema);
        Assert.DoesNotContain(first.Schema, second.Script);
    }
}
