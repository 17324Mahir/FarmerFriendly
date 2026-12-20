using System.Net;
using HarvestBridge.DAL.EF;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests.Logistics;

public sealed class LogisticsReadinessTests
{
    [Theory]
    [InlineData("DROP TABLE [ProviderStaff]")]
    [InlineData("DROP TABLE [Trips]")]
    [InlineData("DROP TABLE [Sessions]")]
    [InlineData("DROP TABLE [Samples]")]
    public async Task Missing_logistics_or_tracking_schema_blocks_readiness_but_not_liveness(string removeTable)
    {
        await using var api = new AccountApi();
        using var browser = api.CreateBrowser();
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();
        await db.Database.EnsureCreatedAsync();

        using var initial = await browser.GetAsync("/api/v1/health/ready");
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);

        await db.Database.ExecuteSqlRawAsync(removeTable);

        using var ready = await browser.GetAsync("/api/v1/health/ready");
        using var live = await browser.GetAsync("/api/v1/health/live");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }
}