using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using HarvestBridge.Api.Modules.Sales;
using HarvestBridge.Api.Platform.Http;
using HarvestBridge.Api.Platform.Identity;
using HarvestBridge.Api.Platform.Persistence;
using HarvestBridge.IntegrationTests.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests;

public sealed class PlatformCommandTests : IAsyncLifetime
{
    private readonly SalesApi api = new(Environment.GetEnvironmentVariable(IsolatedSqlServer.Variable));
    private CurrentActor actor = null!;

    public async Task InitializeAsync()
    {
        await api.Initialize();
        actor = await api.Inspect(db => db.Users.Where(u => u.Email == "coordinator@example.test")
            .Select(u => new CurrentActor(u.Id, u.CooperativeId, u.DisplayName, ParticipantRoles.Coordinator)).SingleAsync());
    }

    public Task DisposeAsync() => api.DisposeAsync().AsTask();

    [Fact]
    public async Task Non_sales_command_reauthorizes_replays_and_shares_keys_with_sales()
    {
        await using var request = api.Services.CreateAsyncScope();
        var runner = request.ServiceProvider.GetRequiredService<ICommandRunner>();
        var key = Guid.NewGuid();
        var input = new { tripId = 21L };
        int executions = 0;
        Task<CommandResponse> Submit() => runner.RunAsync(actor, "logistics.trip.check", input.tripId, key, input,
            async (attempt, ct) =>
            {
                var trip = await FixtureModules.ResourceAsync(attempt.Db, input.tripId, ct);
                if (trip?.OwnerId != actor.UserId) throw new CommandException(403, "forbidden", "Trip access denied.");
            },
            async (attempt, ct) =>
            {
                Assert.Same(attempt.Db, attempt.Services.GetRequiredService<HarvestBridgeDbContext>());
                Assert.NotSame(attempt.Db, request.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>());
                Assert.NotNull(attempt.Db.Database.CurrentTransaction);
                executions++;
                await attempt.Db.Database.ExecuteSqlAsync(
                    $"UPDATE FixtureResources SET Revision=Revision+1 WHERE Id={input.tripId}", ct);
                return new CommandResponse(201, input, [1, 2]);
            }, default);

        Assert.Equal(201, (await Submit()).Status);
        var replay = await Submit();
        Assert.Equal(200, replay.Status);
        Assert.Equal("21", Assert.IsType<JsonElement>(replay.Body).GetProperty("tripId").GetString());
        Assert.Equal(new byte[] { 1, 2 }, replay.Version);
        Assert.Equal(2, (await api.Inspect(db => FixtureModules.ResourceAsync(db, 21)))!.Revision);

        using var coordinator = await api.Browser("coordinator");
        var conflict = await coordinator.Send(HttpMethod.Post, "requests/101/claim", HttpStatusCode.Conflict,
            new { }, SalesHttp.Tag(FixtureModules.Version(1)), key);
        Assert.Equal("idempotency_conflict", conflict.Text("code"));
        Assert.Null((await api.Inspect(db => FixtureModules.ResourceAsync(db, 101)))!.AssignedTo);

        await api.Inspect(db => db.Database.ExecuteSqlAsync(
            $"UPDATE FixtureResources SET OwnerId={0} WHERE Id={input.tripId}"));
        var denied = await Assert.ThrowsAsync<CommandException>(Submit);
        Assert.Equal(403, denied.Status);
        Assert.Equal(1, executions);
    }

    [Fact]
    public async Task Failed_module_write_rolls_back_and_the_same_key_can_commit()
    {
        await using var request = api.Services.CreateAsyncScope();
        var runner = request.ServiceProvider.GetRequiredService<ICommandRunner>();
        var key = Guid.NewGuid();
        var input = new { orderId = 314L };
        Task<CommandResponse> Submit(bool fail, int status = 201) => runner.RunAsync(actor, "settlement.record", input.orderId, key, input,
            (_, _) => Task.CompletedTask,
            async (attempt, ct) =>
            {
                await attempt.Db.Database.ExecuteSqlAsync(
                    $"INSERT INTO FixtureCancellations (OrderId) VALUES ({input.orderId})", ct);
                if (fail) throw new CommandException(409, "fixture_rejected", "Settlement rejected.");
                return new CommandResponse(status, input);
            }, default);
        Task<int> Records() => api.Inspect(db => db.Database.SqlQuery<int>(
            $"SELECT COUNT(*) AS [Value] FROM FixtureCancellations WHERE OrderId={input.orderId}").SingleAsync());

        var rejection = await Assert.ThrowsAsync<CommandException>(() => Submit(true));
        Assert.Equal("fixture_rejected", rejection.Code);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(false, 409));
        Assert.Equal(0, await Records());
        Assert.False(await api.Inspect(db => db.Set<CommandResult>().AnyAsync(row => row.SubmissionKey == key)));
        Assert.Equal(201, (await Submit(false)).Status);
        Assert.Equal(200, (await Submit(false)).Status);
        Assert.Equal(1, await Records());
    }

    [Fact]
    public async Task Existing_persisted_fingerprint_and_response_remain_replayable()
    {
        var key = Guid.NewGuid();
        await api.Inspect(async db =>
        {
            db.Add(new CommandResult
            {
                CooperativeId = actor.CooperativeId, ActorId = actor.UserId, Operation = "plan.quote", TargetId = 5,
                SubmissionKey = key, CommittedAtUtc = DateTime.UtcNow,
                RequestHash = SHA256.HashData("""{"lotId":"11","price":"12.50"}"""u8),
                ResultJson = """{"status":201,"body":{"round":2},"version":"AQI="}"""
            });
            return await db.SaveChangesAsync();
        });

        await using var scope = api.Services.CreateAsyncScope();
        var runner = scope.ServiceProvider.GetRequiredService<ICommandRunner>();
        var replay = await runner.RunAsync(actor, "plan.quote", 5, key, new { lotId = 11L, price = 12.5m },
            (_, _) => Task.CompletedTask, (_, _) => throw new InvalidOperationException("Replay executed a second time."), default);
        Assert.Equal(200, replay.Status);
        Assert.Equal(2, Assert.IsType<JsonElement>(replay.Body).GetProperty("round").GetInt32());
        Assert.Equal(new byte[] { 1, 2 }, replay.Version);
    }
}
