using System.Net;
using HarvestBridge.Api.Platform.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests;

public sealed class DatabaseReadinessTests
{
    [Fact]
    public async Task Readiness_requires_the_application_schema_while_liveness_only_checks_the_host()
    {
        await using var api = new AccountApi();
        using var browser = api.CreateBrowser();
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();

        Assert.True(await db.Database.CanConnectAsync());
        await AssertHealth(HttpStatusCode.ServiceUnavailable);

        await db.Database.EnsureCreatedAsync();
        await AssertHealth(HttpStatusCode.OK);

        await db.Database.ExecuteSqlRawAsync("DROP TABLE [Plans]");
        await AssertHealth(HttpStatusCode.ServiceUnavailable);

        async Task AssertHealth(HttpStatusCode expectedReadiness)
        {
            using var live = await browser.GetAsync("/api/v1/health/live");
            using var ready = await browser.GetAsync("/api/v1/health/ready");
            Assert.Equal(HttpStatusCode.OK, live.StatusCode);
            Assert.Equal(expectedReadiness, ready.StatusCode);
        }
    }
}
