using System.Net;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.DAL.Model;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Sales;

internal sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(IsolatedSqlServer.Variable)))
            Skip = "Set HARVESTBRIDGE_TEST_SQLSERVER to opt into SQL Server verification in a generated test schema.";
    }
}

public sealed class SqlServerReplayTests
{
    [SqlServerFact]
    public async Task Concurrent_confirmations_replay_once_and_dispatch_excludes_cancellation()
    {
        await using var api = new SalesApi(Environment.GetEnvironmentVariable(IsolatedSqlServer.Variable)!);
        await api.Initialize();
        using var first = await api.Browser("coordinator");
        using var second = await api.Browser("coordinator");
        using var a = await api.Browser("buyer-a");
        using var b = await api.Browser("buyer-b");
        var quoted = await SalesWorkflowTests.Issue(first, await SalesWorkflowTests.CreateDraft(first));
        await SalesWorkflowTests.Accept(quoted, a, b);
        var key = Guid.NewGuid();
        var replies = await Task.WhenAll(
            SalesWorkflowTests.Confirm(first, quoted, key, HttpStatusCode.Created, HttpStatusCode.OK),
            SalesWorkflowTests.Confirm(second, quoted, key, HttpStatusCode.Created, HttpStatusCode.OK));
        Assert.Single(replies, x => x.Status == HttpStatusCode.Created);
        Assert.Single(replies, x => x.Status == HttpStatusCode.OK);
        Assert.Equal(replies[0].Body.GetProperty("orders").GetRawText(), replies[1].Body.GetProperty("orders").GetRawText());
        Assert.Equal(2, await api.Inspect(db => db.Set<SalesOrder>().CountAsync()));
        Assert.Equal(5, await api.Inspect(db => db.Set<OrderLine>().CountAsync()));

        // The operator handoff acquires the same plan lock as the actual cancellation endpoint.
        var confirmedTag = replies.Single(x => x.Status == HttpStatusCode.Created).RequiredTag;
        // Position the fixture at the dispatch boundary: all lines were collected and the
        // overnight storage operator returned the stored lines to the trip operator.
        await api.Inspect(db => db.Database.ExecuteSqlRawAsync(
            "UPDATE FixtureBookings SET State='Collected' WHERE State='Reserved'"));
        await api.Inspect(db => db.Database.ExecuteSqlRawAsync(
            "UPDATE FixtureResources SET Grams=330000, Crates=15 WHERE Id=71"));
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> Dispatch()
        {
            await signal.Task;
            await using var services = api.Services.CreateAsyncScope();
            var scope = services.ServiceProvider.GetRequiredService<SalesScope>();
            await using var tx = await scope.Db.Database.BeginTransactionAsync();
            var plan = await scope.LockPlan(long.Parse(quoted.Plan, System.Globalization.CultureInfo.InvariantCulture), default);
            if (plan.State != "Confirmed") return false;
            Assert.Equal(5, await scope.Db.Database.ExecuteSqlRawAsync(
                "UPDATE FixtureBookings SET State='Dispatched' WHERE State='Collected'"));
            await tx.CommitAsync();
            return true;
        }
        async Task<SalesReply> Cancel()
        {
            await signal.Task;
            return await first.Send(HttpMethod.Post, $"plans/{quoted.Plan}/cancel", HttpStatusCode.OK,
                new { reason = "Cancellation during dispatch" }, confirmedTag, alternative: HttpStatusCode.Conflict);
        }
        var dispatch = Dispatch();
        var cancel = Cancel();
        signal.SetResult();
        await Task.WhenAll(dispatch, cancel);
        var dispatched = await dispatch;
        var cancellation = await cancel;
        Assert.Equal(dispatched ? HttpStatusCode.Conflict : HttpStatusCode.OK, cancellation.Status);
        Assert.Equal(dispatched ? "Confirmed" : "CancelPending",
            await api.Inspect(db => db.Set<SalesPlan>().Select(p => p.State).SingleAsync()));
        var state = dispatched ? "Dispatched" : "Collected";
        Assert.Equal(5, await api.Inspect(db =>
            db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM FixtureBookings WHERE State={state}").SingleAsync()));
        Assert.Equal(0L, await api.Inspect(db => db.Lots.Where(l => l.Id == 11).Select(l => l.AvailableG).SingleAsync()));
    }
}
