using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Sdk;

namespace HarvestBridge.IntegrationTests.Logistics;

internal sealed class LogisticsApi : AccountApi
{
    public const string Password = "Logistics-fixture-42!";
    private readonly Dictionary<string, int> users = [];
    public long VehicleId { get; private set; }
    public long TripId { get; private set; }
    public long ProfileId { get; private set; }
    public long BayId { get; private set; }
    public long DayId { get; private set; }
    public long LotId => LotIds[0];
    public long[] LotIds { get; private set; } = [];
    public long RequestId => RequestAId;
    public long RequestAId { get; private set; }
    public long RequestBId { get; private set; }
    public DateOnly Today { get; private set; }
    public DateTime PickupFromUtc { get; private set; }
    public DateTime PickupToUtc { get; private set; }
    public DateTime DeliverFromUtc { get; private set; }
    public DateTime DeliverToUtc { get; private set; }

    public async Task InitializeAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();
        await db.Database.EnsureCreatedAsync();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        foreach (var (label, role) in new[]
        {
            ("farmer", ParticipantRoles.Farmer), ("farmer-b", ParticipantRoles.Farmer), ("farmer-c", ParticipantRoles.Farmer),
            ("buyer", ParticipantRoles.Buyer), ("buyer-b", ParticipantRoles.Buyer),
            ("coordinator", ParticipantRoles.Coordinator), ("other-coordinator", ParticipantRoles.Coordinator),
            ("transport", ParticipantRoles.TransportOperator), ("other-transport", ParticipantRoles.TransportOperator),
            ("storage", ParticipantRoles.StorageOperator), ("other-storage", ParticipantRoles.StorageOperator),
            ("driver", ParticipantRoles.Driver), ("other-driver", ParticipantRoles.Driver)
        })
        {
            var email = label + "@logistics.example.test";
            var user = new ApplicationUser
            {
                Email = email,
                UserName = email,
                DisplayName = label,
                CooperativeId = 1
            };
            var created = await manager.CreateAsync(user, Password);
            Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
            Assert.True((await manager.AddToRoleAsync(user, role)).Succeeded);
            users.Add(label, user.Id);
        }
        Services.GetRequiredService<IConfiguration>()["Logistics:CoordinatorByProvider:1"] =
            UserId("coordinator").ToString(CultureInfo.InvariantCulture);
        Services.GetRequiredService<IConfiguration>()["Logistics:CoordinatorByProvider:2"] =
            UserId("other-coordinator").ToString(CultureInfo.InvariantCulture);
        foreach (var (label, provider) in new[]
        {
            ("transport", 1L), ("driver", 1L), ("other-transport", 2L), ("other-driver", 2L),
            ("storage", 3L), ("other-storage", 4L)
        })
            db.ProviderStaff.Add(new ProviderStaff { ProviderId = provider, UserId = UserId(label) });

        Today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
        var midnightUtc = Today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-6);
        PickupFromUtc = midnightUtc;
        PickupToUtc = midnightUtc.AddDays(1);
        DeliverFromUtc = midnightUtc.AddDays(1);
        DeliverToUtc = midnightUtc.AddDays(1).AddHours(12);
        var vehicle = new Vehicle
        {
            ProviderId = 1,
            Registration = "DHAKA-FIXTURE-01",
            RatedGrossG = 1_000_000,
            RatedCrates = 50
        };
        var profile = new StorageProfile
        {
            ProviderId = 3,
            CropId = 1,
            ProfileCode = "TOMATO-CRATES",
            Revision = 1,
            FactoryKind = "VentilatedCrates"
        };
        var bay = new StorageBay { ProviderId = 3, Code = "OVERNIGHT-A", Location = "Dhaka cooperative depot" };
        db.Vehicles.Add(vehicle);
        db.StorageProfiles.Add(profile);
        db.StorageBays.Add(bay);
        await db.SaveChangesAsync();
        VehicleId = vehicle.Id;
        ProfileId = profile.Id;
        BayId = bay.Id;
        var trip = new Trip
        {
            VehicleId = vehicle.Id,
            CoordinatorId = UserId("coordinator"),
            DriverId = UserId("driver"),
            DriverAssignmentRevision = 1,
            Destination = "Dhaka market",
            PickupFromUtc = PickupFromUtc,
            PickupToUtc = PickupToUtc,
            DeliverFromUtc = DeliverFromUtc,
            DeliverToUtc = DeliverToUtc,
            MaxGrossG = 1_000_000,
            MaxCrates = 50,
            FareBudgetBdt = 4000m
        };
        var day = new BayDay
        {
            BayId = bay.Id,
            ProfileId = profile.Id,
            LocalDate = Today,
            MaxGrossG = 330000,
            MaxCrates = 15
        };
        db.Trips.Add(trip);
        db.BayDays.Add(day);
        var lots = new[] { ("farmer", 400000L), ("farmer-b", 300000L), ("farmer-c", 200000L) }
            .Select((row, index) => new Lot
            {
                CooperativeId = 1,
                FarmerId = UserId(row.Item1),
                CropId = 1,
                GradeId = 2,
                AvailableG = row.Item2,
                PricePerKg = 100m,
                PaymentTerm = index == 1 ? "ProduceAdvance" : index == 2 ? "FreightOnlyAdvance" : "CashOnDelivery",
                AdvancePercent = index == 1 ? 30m : null,
                PickupPoint = row.Item1 + " collection gate",
                PackingDetails = "Clean ventilated crates",
                PickupStartUtc = PickupFromUtc,
                PickupEndUtc = PickupToUtc,
                PublishedAtUtc = PickupFromUtc.AddDays(-1),
                PublicationState = "Published"
            }).ToArray();
        db.Lots.AddRange(lots);
        var requestA = new BuyerRequest
        {
            CooperativeId = 1,
            BuyerId = UserId("buyer"),
            CropId = 1,
            GradeId = 2,
            RequestedG = 500000,
            Destination = "Dhaka market",
            DeliveryStartUtc = DeliverFromUtc,
            DeliveryEndUtc = DeliverToUtc,
            SubmittedAtUtc = PickupFromUtc
        };
        var requestB = new BuyerRequest
        {
            CooperativeId = 1,
            BuyerId = UserId("buyer-b"),
            CropId = 1,
            GradeId = 2,
            RequestedG = 300000,
            Destination = "Dhaka market",
            DeliveryStartUtc = DeliverFromUtc,
            DeliveryEndUtc = DeliverToUtc,
            StorageFrom = Today,
            StorageUntil = Today.AddDays(1),
            SubmittedAtUtc = PickupFromUtc
        };
        db.Requests.AddRange(requestA, requestB);
        await db.SaveChangesAsync();
        TripId = trip.Id;
        DayId = day.Id;
        LotIds = lots.Select(l => l.Id).ToArray();
        RequestAId = requestA.Id;
        RequestBId = requestB.Id;
    }

    public int UserId(string label) => users[label];

    public async Task<int[]> SeedDriversAsync(int count, long providerId = 1)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var ids = new int[count];

        for (var index = 0; index < count; index++)
        {
            var email = $"driver-option-{index}@logistics.example.test";
            var user = new ApplicationUser
            {
                Email = email,
                UserName = email,
                DisplayName = $"Option Driver {index}",
                CooperativeId = 1
            };
            var created = await manager.CreateAsync(user, Password);
            Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
            var assigned = await manager.AddToRoleAsync(user, ParticipantRoles.Driver);
            Assert.True(assigned.Succeeded, string.Join("; ", assigned.Errors.Select(e => e.Description)));
            db.ProviderStaff.Add(new ProviderStaff { ProviderId = providerId, UserId = user.Id });
            ids[index] = user.Id;
        }

        await db.SaveChangesAsync();
        return ids;
    }

    public Task<LogisticsBrowser> BrowserAsync(string? label = null) =>
        LogisticsBrowser.OpenAsync(this, label);

    public async Task<T> InspectAsync<T>(Func<HarvestBridgeDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>());
    }
}

internal sealed class LogisticsBrowser(HttpClient client, string csrf) : IDisposable
{
    public HttpClient Client => client;
    public static async Task<LogisticsBrowser> OpenAsync(LogisticsApi api, string? label)
    {
        var client = api.CreateBrowser();
        try
        {
            var session = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/session");
            var token = session.GetProperty("csrfToken").GetString()!;
            if (label is not null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
                {
                    Content = JsonContent.Create(new { email = label + "@logistics.example.test", password = LogisticsApi.Password })
                };
                request.Headers.Add("X-CSRF-TOKEN", token);
                using var response = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                session = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/session");
                Assert.True(session.GetProperty("authenticated").GetBoolean());
                token = session.GetProperty("csrfToken").GetString()!;
            }
            return new LogisticsBrowser(client, token);
        }
        catch { client.Dispose(); throw; }
    }

    public async Task<LogisticsReply> SendAsync(HttpMethod method, string path, HttpStatusCode expectedStatus,
        object? body = null, string? etag = null, Guid? key = null, bool includeKey = true, bool createOnly = false)
    {
        var url = path.StartsWith("/api/v1/", StringComparison.Ordinal) ? path : "/api/v1/" + path.TrimStart('/');
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body, options: ApiJson.Options);
        if (method != HttpMethod.Get)
        {
            request.Headers.Add("X-CSRF-TOKEN", csrf);
            if (includeKey) request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString("D"));
        }
        if (etag is not null) request.Headers.Add("If-Match", etag);
        if (createOnly) request.Headers.Add("If-None-Match", "*");
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        if (response.StatusCode != expectedStatus)
            throw new XunitException($"{method} {url}: expected {(int)expectedStatus}, got {(int)response.StatusCode}: {text}");
        using var document = JsonDocument.Parse(text);
        var result = document.RootElement.Clone();
        if ((int)expectedStatus >= 400)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal((int)expectedStatus, result.GetProperty("status").GetInt32());
        }
        return new LogisticsReply(result, response.Headers.ETag?.ToString(), response.StatusCode);
    }

    public async Task<string> RequestTagAsync(long requestId)
    {
        var queue = await SendAsync(HttpMethod.Get, "requests", HttpStatusCode.OK);
        return queue.Body.GetProperty("items").EnumerateArray()
            .Single(row => row.GetProperty("requestId").GetString() == requestId.ToString(CultureInfo.InvariantCulture))
            .GetProperty("etag").GetString()!;
    }

    public void Dispose() => client.Dispose();
}

internal sealed record LogisticsReply(JsonElement Body, string? Tag, HttpStatusCode Status)
{
    public string RequiredTag => Tag ?? throw new XunitException("Expected an ETag.");
    public string Text(string field) => Body.GetProperty(field).GetString()!;
}