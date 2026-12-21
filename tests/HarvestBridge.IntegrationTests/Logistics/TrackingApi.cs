using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HarvestBridge.BLL.Services.Tracking;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using HarvestBridge.DAL.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HarvestBridge.IntegrationTests.Logistics;

internal sealed class TrackingClock : TimeProvider
{
    public DateTimeOffset Now { get; private set; } = new(2030, 1, 10, 8, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
    public void Advance(TimeSpan interval) => Now = Now.Add(interval);
}

internal sealed class TrackingApi : AccountApi
{
    internal const string Password = "Tracking-fixture-42!";
    internal const long ProviderId = 8101;
    internal const long OtherProviderId = 8102;
    private readonly Dictionary<string, int> users = new();
    internal TrackingClock Clock { get; } = new();
    internal long TripId { get; private set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    internal async Task InitializeAsync(string status = "Dispatched")
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();
        await db.Database.EnsureCreatedAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;");
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        foreach (var item in new[]
        {
            ("driver", ParticipantRoles.Driver),
            ("other-driver", ParticipantRoles.Driver),
            ("alien-driver", ParticipantRoles.Driver),
            ("coordinator", ParticipantRoles.Coordinator),
            ("other-coordinator", ParticipantRoles.Coordinator),
            ("buyer", ParticipantRoles.Buyer)
        })
        {
            var email = item.Item1 + "@tracking.example.test";
            var user = new ApplicationUser
            {
                CooperativeId = Cooperative.PilotId,
                DisplayName = item.Item1,
                UserName = email,
                Email = email
            };
            var created = await manager.CreateAsync(user, Password);
            Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
            Assert.True((await manager.AddToRoleAsync(user, item.Item2)).Succeeded);
            users.Add(item.Item1, user.Id);
        }

        db.Providers.AddRange(
            new Provider { Id = ProviderId, CooperativeId = Cooperative.PilotId, Kind = "Transport", Name = "Tracking test transport" },
            new Provider { Id = OtherProviderId, CooperativeId = Cooperative.PilotId, Kind = "Transport", Name = "Other tracking transport" });
        await db.SaveChangesAsync();
        db.ProviderStaff.AddRange(
            new ProviderStaff { ProviderId = ProviderId, UserId = UserId("driver") },
            new ProviderStaff { ProviderId = ProviderId, UserId = UserId("other-driver") },
            new ProviderStaff { ProviderId = OtherProviderId, UserId = UserId("alien-driver") });

        var vehicle = new Vehicle
        {
            ProviderId = ProviderId,
            Registration = "TRACKING-TEST-01",
            RatedGrossG = 1000000,
            RatedCrates = 50
        };
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();

        var trip = new Trip
        {
            VehicleId = vehicle.Id,
            CoordinatorId = UserId("coordinator"),
            DriverId = UserId("driver"),
            DriverAssignmentRevision = 1,
            Destination = "Dhaka tracking test",
            PickupFromUtc = Clock.Now.UtcDateTime.AddHours(-3),
            PickupToUtc = Clock.Now.UtcDateTime.AddHours(-2),
            DeliverFromUtc = Clock.Now.UtcDateTime.AddHours(-1),
            DeliverToUtc = Clock.Now.UtcDateTime.AddHours(1),
            MaxGrossG = 1000000,
            MaxCrates = 50,
            FareBudgetBdt = 4000,
            Status = status,
            DispatchedAtUtc = status == "Dispatched" ? Clock.Now.UtcDateTime.AddMinutes(-1) : null
        };
        db.Trips.Add(trip);
        await db.SaveChangesAsync();
        TripId = trip.Id;
    }

    internal int UserId(string label) => users[label];
    internal Task<TrackingBrowser> BrowserAsync(string? label = null) => TrackingBrowser.OpenAsync(this, label);

    internal async Task<T> InspectAsync<T>(Func<HarvestBridgeDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>());
    }

    internal Task ChangeTripAsync(string? driver = null, string? status = null) => InspectAsync(async db =>
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var trip = await new LogisticsRepository(db).LockTripAsync(TripId, CancellationToken.None);
        Assert.NotNull(trip);
        await TrackingLifecycle.CloseAsync(db, TripId,
            driver is not null ? "DriverReassigned" : "Trip" + status,
            Clock.Now.UtcDateTime, CancellationToken.None);
        if (driver is not null)
        {
            trip.DriverId = UserId(driver);
            trip.DriverAssignmentRevision++;
        }
        if (status is not null) trip.Status = status;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    });
}

internal sealed class TrackingBrowser : IDisposable
{
    private readonly string csrf;
    private TrackingBrowser(HttpClient client, string csrf)
    {
        Client = client;
        this.csrf = csrf;
    }
    internal HttpClient Client { get; }

    internal static async Task<TrackingBrowser> OpenAsync(TrackingApi api, string? label)
    {
        var client = api.CreateBrowser();
        try
        {
            var session = await SessionAsync(client);
            if (label is not null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login");
                request.Headers.Add("X-CSRF-TOKEN", session.GetProperty("csrfToken").GetString());
                request.Content = JsonContent.Create(new
                {
                    email = label + "@tracking.example.test",
                    password = TrackingApi.Password
                });
                using var response = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                session = await SessionAsync(client);
            }
            return new TrackingBrowser(client, session.GetProperty("csrfToken").GetString()!);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    internal Task<HttpResponseMessage> GetAsync(string path) => Client.GetAsync(path);

    internal async Task<HttpResponseMessage> PostAsync(string path, object body, Guid? key = null,
        bool includeKey = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("X-CSRF-TOKEN", csrf);
        if (includeKey) request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString("D"));
        request.Content = JsonContent.Create(body, options: ApiJson.Options);
        return await Client.SendAsync(request);
    }

    private static async Task<JsonElement> SessionAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/v1/auth/session");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    public void Dispose() => Client.Dispose();
}