using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using HarvestBridge.DAL.EF;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests;

public sealed class DatabaseReadinessTests
{
    [Fact]
    public async Task An_unreachable_sql_server_returns_service_unavailable_on_database_endpoints()
    {
        // Reserve a loopback port without listening so it cannot be assigned to another service.
        using var closedPort = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        closedPort.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)closedPort.LocalEndPoint!).Port;

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:HarvestBridge",
                $"Server=tcp:127.0.0.1,{port};Database=HarvestBridge;Encrypt=True;Connect Timeout=1;ConnectRetryCount=0;Pooling=False"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var live = await client.GetAsync("/api/v1/health/live");
        using var ready = await client.GetAsync("/api/v1/health/ready");
        using var crops = await client.GetAsync("/api/v1/crops");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, crops.StatusCode);

        using var problem = JsonDocument.Parse(await crops.Content.ReadAsStringAsync());
        Assert.Equal("database_unavailable", problem.RootElement.GetProperty("code").GetString());
    }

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
