using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests.Marketplace
{
    internal sealed class MarketplaceApi : AccountApi
    {
        public const long CropId = 1001;
        public const long GradeId = 2001;
        public const long OtherCropId = 1002;
        public const long OtherGradeId = 2002;
        public const string Password = "Marketplace-fixture-42!";

        private readonly Dictionary<string, int> _accounts = new();

        public async Task InitializeAsync()
        {
            await using var scope = Services.CreateAsyncScope();
            var db = scope.ServiceProvider
                .GetRequiredService<HarvestBridgeDbContext>();

            await db.Database.EnsureCreatedAsync();
            await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;");

            var users = scope.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();

            foreach (var account in new[]
            {
                (Label: "farmer", Role: ParticipantRoles.Farmer),
                (Label: "other-farmer", Role: ParticipantRoles.Farmer),
                (Label: "buyer", Role: ParticipantRoles.Buyer),
                (Label: "other-buyer", Role: ParticipantRoles.Buyer),
                (Label: "coordinator", Role: ParticipantRoles.Coordinator),
                (Label: "other-coordinator", Role: ParticipantRoles.Coordinator)
            })
            {
                var email = account.Label + "@marketplace.example.test";
                var user = new ApplicationUser
                {
                    UserName = email,
                    Email = email,
                    DisplayName = account.Label,
                    CooperativeId = Cooperative.PilotId
                };

                var created = await users.CreateAsync(user, Password);
                Assert.True(created.Succeeded,
                    string.Join("; ",
                        created.Errors.Select(error => error.Description)));

                var assigned = await users.AddToRoleAsync(user, account.Role);
                Assert.True(assigned.Succeeded,
                    string.Join("; ",
                        assigned.Errors.Select(error => error.Description)));

                _accounts.Add(account.Label, user.Id);
            }

            db.Crops.AddRange(
                new Crop
                {
                    Id = CropId,
                    Name = "Test tomatoes",
                    IsActive = true
                },
                new Crop
                {
                    Id = OtherCropId,
                    Name = "Test potatoes",
                    IsActive = true
                });

            db.Grades.AddRange(
                new Grade
                {
                    Id = GradeId,
                    CropId = CropId,
                    Code = "A",
                    IsActive = true
                },
                new Grade
                {
                    Id = OtherGradeId,
                    CropId = OtherCropId,
                    Code = "A",
                    IsActive = true
                });

            await db.SaveChangesAsync();
        }

        public int UserId(string label)
        {
            return _accounts[label];
        }

        public Task<MarketplaceBrowser> BrowserAsync(string? label = null)
        {
            return MarketplaceBrowser.OpenAsync(this, label);
        }

        public async Task<T> InspectAsync<T>(
            Func<HarvestBridgeDbContext, Task<T>> action)
        {
            await using var scope = Services.CreateAsyncScope();
            var db = scope.ServiceProvider
                .GetRequiredService<HarvestBridgeDbContext>();

            return await action(db);
        }

        public Task<long> SeedLotAsync(
            string owner = "farmer",
            long availableG = 400000,
            string publicationState = "Published")
        {
            return InspectAsync(async db =>
            {
                var lot = new Lot
                {
                    CooperativeId = Cooperative.PilotId,
                    FarmerId = UserId(owner),
                    CropId = CropId,
                    GradeId = GradeId,
                    AvailableG = availableG,
                    PricePerKg = 80.00m,
                    PaymentTerm = "CashOnDelivery",
                    PickupPoint = "Private collection gate",
                    PickupStartUtc = new DateTime(
                        2030, 1, 10, 8, 0, 0, DateTimeKind.Utc),
                    PickupEndUtc = new DateTime(
                        2030, 1, 10, 12, 0, 0, DateTimeKind.Utc),
                    PackingDetails = "Private packing instructions",
                    PublicationState = publicationState,
                    OfferRevision = 1,
                    PublishedAtUtc = new DateTime(
                        2030, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                };

                db.Lots.Add(lot);
                await db.SaveChangesAsync();
                return lot.Id;
            });
        }
    }

    internal sealed class MarketplaceBrowser : IDisposable
    {
        private readonly string _csrfToken;

        private MarketplaceBrowser(
            HttpClient client,
            string csrfToken,
            int? userId)
        {
            Client = client;
            _csrfToken = csrfToken;
            UserId = userId;
        }

        public HttpClient Client { get; }

        public int? UserId { get; }

        public static async Task<MarketplaceBrowser> OpenAsync(
            MarketplaceApi api,
            string? label)
        {
            var client = api.CreateBrowser();

            try
            {
                var session = await ReadSessionAsync(client);

                if (label is not null)
                {
                    using var login = new HttpRequestMessage(
                        HttpMethod.Post, "/api/v1/auth/login");

                    login.Headers.Add(
                        "X-CSRF-TOKEN",
                        session.GetProperty("csrfToken").GetString());

                    login.Content = JsonContent.Create(new
                    {
                        email = label + "@marketplace.example.test",
                        password = MarketplaceApi.Password
                    });

                    using var response = await client.SendAsync(login);
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                    session = await ReadSessionAsync(client);
                    Assert.True(
                        session.GetProperty("authenticated").GetBoolean());
                }

                int? userId = null;

                if (session.TryGetProperty("user", out var user) &&
                    user.ValueKind == JsonValueKind.Object)
                {
                    userId = user.GetProperty("id").GetInt32();
                }

                return new MarketplaceBrowser(
                    client,
                    session.GetProperty("csrfToken").GetString()!,
                    userId);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        public Task<HttpResponseMessage> GetAsync(string path)
        {
            return Client.GetAsync(path);
        }

        public async Task<HttpResponseMessage> SendAsync(
            HttpMethod method,
            string path,
            object? body = null,
            string? etag = null,
            Guid? key = null,
            bool includeKey = true)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Add("X-CSRF-TOKEN", _csrfToken);

            if (includeKey)
            {
                request.Headers.Add(
                    "Idempotency-Key",
                    (key ?? Guid.NewGuid()).ToString("D"));
            }

            if (etag is not null)
            {
                request.Headers.TryAddWithoutValidation("If-Match", etag);
            }

            if (body is not null)
            {
                request.Content = JsonContent.Create(
                    body, options: ApiJson.Options);
            }

            return await Client.SendAsync(request);
        }

        public void Dispose()
        {
            Client.Dispose();
        }

        private static async Task<JsonElement> ReadSessionAsync(
            HttpClient client)
        {
            using var response = await client.GetAsync(
                "/api/v1/auth/session");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
    }
}