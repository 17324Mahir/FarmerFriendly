using System.Security.Claims;
using HarvestBridge.BLL.Services.Identity;
using HarvestBridge.DAL.Model;
using HarvestBridge.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests.Sales;

public sealed class ParticipantResourceTests
{
    [Fact]
    public async Task All_six_roles_require_the_matching_participant_and_cooperative()
    {
        await using var api = new SalesApi();
        await api.Initialize();
        await using var scope = api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUser>>();
        var policy = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var actors = new Dictionary<string, (int Id, ClaimsPrincipal Principal)>();
        foreach (var account in new[] { "farm-1", "buyer-a", "coordinator", "transport", "storage", "driver" })
        {
            var user = await users.FindByEmailAsync(account + "@example.test");
            Assert.NotNull(user);
            actors.Add(account, (user.Id, await signIn.CreateUserPrincipalAsync(user)));
        }
        var unauthenticated = new ClaimsPrincipal(new ClaimsIdentity());
        var cases = new Dictionary<string, Func<int, int, ParticipantResource>>
        {
            ["farm-1"] = ParticipantResource.Farmer,
            ["buyer-a"] = ParticipantResource.Buyer,
            ["coordinator"] = (coop, id) => ParticipantResource.Coordinator(coop, id),
            ["transport"] = (coop, id) => ParticipantResource.TransportOperator(coop, 15, new(coop, 15, id)),
            ["storage"] = (coop, id) => ParticipantResource.StorageOperator(coop, 25, new(coop, 25, id)),
            ["driver"] = (coop, id) => ParticipantResource.StartDriverSharing(
                new(coop, 101, 15, actors["coordinator"].Id, id, 1, "Dispatched"), new(coop, 15, id))
        };
        foreach (var (account, makeResource) in cases)
        {
            var (id, principal) = actors[account];
            var resource = makeResource(1, id);
            Assert.True(await Allowed(principal, resource), account);
            Assert.False(await Allowed(unauthenticated, resource), account);
            Assert.False(await Allowed(principal, makeResource(2, id)), account);
            Assert.False(await Allowed(principal, makeResource(1, id + 100)), account);
            foreach (var (other, entry) in actors.Where(a => a.Key != account))
                Assert.False(await Allowed(entry.Principal, makeResource(1, entry.Id)), $"{other} as {account}");
        }

        var providerOperator = actors["transport"];
        Assert.False(await Allowed(providerOperator.Principal, ParticipantResource.TransportOperator(1, 15, null)));
        Assert.False(await Allowed(providerOperator.Principal, ParticipantResource.TransportOperator(1, 15, new(1, 25, providerOperator.Id))));
        Assert.False(await Allowed(providerOperator.Principal, ParticipantResource.TransportOperator(1, 15, new(2, 15, providerOperator.Id))));

        var driver = actors["driver"];
        var coordinator = actors["coordinator"];
        var trip = new TrackingTripFacts(1, 101, 15, coordinator.Id, driver.Id, 7, "Dispatched");
        var staff = new ProviderStaffFacts(1, 15, driver.Id);
        var session = new SharingSessionFacts(trip.TripId, driver.Id, 7, null);
        Assert.True(await Allowed(driver.Principal, ParticipantResource.SubmitDriverFix(trip, staff, session)));
        Assert.True(await Allowed(coordinator.Principal, ParticipantResource.ReadLiveLocation(trip, session)));
        Assert.False(await Allowed(driver.Principal, ParticipantResource.StartDriverSharing(trip with { State = "Open" }, staff)));
        Assert.False(await Allowed(driver.Principal, ParticipantResource.SubmitDriverFix(trip, null, session)));
        Assert.False(await Allowed(actors["buyer-a"].Principal, ParticipantResource.ReadLiveLocation(trip, session)));
        foreach (var wrong in new[] { null, session with { TripId = 999 }, session with { DriverId = driver.Id + 1 },
                     session with { DriverAssignmentRevision = 6 }, session with { EndedAtUtc = DateTime.UtcNow } })
        {
            Assert.False(await Allowed(driver.Principal, ParticipantResource.SubmitDriverFix(trip, staff, wrong)));
            Assert.False(await Allowed(coordinator.Principal, ParticipantResource.ReadLiveLocation(trip, wrong)));
        }
        foreach (var state in new[] { "Completed", "Cancelled" })
        {
            Assert.False(await Allowed(driver.Principal, ParticipantResource.SubmitDriverFix(trip with { State = state }, staff, session)));
            Assert.False(await Allowed(coordinator.Principal, ParticipantResource.ReadLiveLocation(trip with { State = state }, session)));
        }

        async Task<bool> Allowed(ClaimsPrincipal principal, ParticipantResource resource) =>
            (await policy.AuthorizeAsync(principal, resource, ParticipantResourcePolicy.Name)).Succeeded;
    }
}
