using System.Net;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Sales;

public sealed class SalesInputTests
{
    [Fact]
    public async Task Claim_rejects_a_supplied_actor_and_does_not_consume_the_submission_key()
    {
        await using var api = new SalesApi();
        await api.Initialize();
        using var coordinator = await api.Browser("coordinator");
        var version = SalesHttp.Tag(FixtureModules.Version(1));
        var key = Guid.NewGuid();
        await coordinator.Send(HttpMethod.Post, "requests/101/claim", HttpStatusCode.BadRequest,
            new { coordinatorId = 100 }, version, key);
        Assert.Equal(0, await api.Inspect(db => db.Set<CommandResult>().CountAsync()));
        await coordinator.Send(HttpMethod.Post, "requests/101/claim", HttpStatusCode.OK,
            new { }, version, key);
        Assert.Equal(1, await api.Inspect(db => db.Set<CommandResult>().CountAsync()));
    }
}
