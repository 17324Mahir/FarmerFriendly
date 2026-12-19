using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests.Marketplace
{
    public class MarketplaceClaimTests : IAsyncLifetime
    {
        private readonly MarketplaceApi _api = new();

        public Task InitializeAsync()
        {
            return _api.InitializeAsync();
        }

        public Task DisposeAsync()
        {
            return _api.DisposeAsync().AsTask();
        }

        [Fact]
        public async Task Existing_sales_claim_assigns_the_real_request_without_changing_stock()
        {
            var lotId = await _api.SeedLotAsync();
            using var buyer = await _api.BrowserAsync("buyer");
            using var coordinator = await _api.BrowserAsync("coordinator");
            using var otherCoordinator =
                await _api.BrowserAsync("other-coordinator");

            using var created = await buyer.SendAsync(
                HttpMethod.Post, "/api/v1/requests", Input(lotId));
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var id = Id(await Body(created));
            var path = "/api/v1/requests/" + id;

            using var queueResponse =
                await coordinator.GetAsync("/api/v1/requests");
            Assert.Equal(HttpStatusCode.OK, queueResponse.StatusCode);
            var queue = Assert.Single((await Body(queueResponse))
                .GetProperty("items").EnumerateArray());
            Assert.Equal(id, Id(queue));
            Assert.Equal(JsonValueKind.Null,
                queue.GetProperty("assignedCoordinatorId").ValueKind);

            foreach (var field in new[]
            {
                "destination", "buyerId", "buyer", "email", "lots", "lotIds"
            })
            {
                Assert.False(queue.TryGetProperty(field, out _), field);
            }

            var tag = queue.GetProperty("etag").GetString()!;
            Assert.Equal(created.Headers.ETag!.Tag, tag);

            using var beforeClaim = await coordinator.GetAsync(path);
            await Problem(beforeClaim, HttpStatusCode.Forbidden);

            using var missingVersion = await coordinator.SendAsync(
                HttpMethod.Post, path + "/claim");
            await Problem(missingVersion, (HttpStatusCode)428);

            var key = Guid.NewGuid();
            using var claimed = await coordinator.SendAsync(
                HttpMethod.Post, path + "/claim", etag: tag, key: key);
            Assert.Equal(HttpStatusCode.OK, claimed.StatusCode);
            var claim = await Body(claimed);
            Assert.Equal(id, Id(claim));
            Assert.Equal(1, claim.GetProperty("revision").GetInt32());
            Assert.Equal(_api.UserId("coordinator"),
                claim.GetProperty("coordinatorId").GetInt32());
            var assignedTag = claimed.Headers.ETag!.Tag;
            Assert.NotEqual(tag, assignedTag);

            using var replay = await coordinator.SendAsync(
                HttpMethod.Post, path + "/claim", etag: tag, key: key);
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(assignedTag, replay.Headers.ETag!.Tag);

            using var assignedDetail = await coordinator.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, assignedDetail.StatusCode);
            var detail = await Body(assignedDetail);
            Assert.Equal("Private buyer destination",
                detail.GetProperty("destination").GetString());
            Assert.Equal(assignedTag, assignedDetail.Headers.ETag!.Tag);
            var source = Assert.Single(
                detail.GetProperty("lots").EnumerateArray());
            Assert.False(source.TryGetProperty("pickupPoint", out _));
            Assert.False(source.TryGetProperty("packingDetails", out _));
            Assert.False(source.TryGetProperty("email", out _));

            using var linkedDetail = await coordinator.GetAsync(
                $"/api/v1/buyers/{_api.UserId("buyer")}/requests/{id}");
            Assert.Equal(HttpStatusCode.OK, linkedDetail.StatusCode);

            using var otherDetail = await otherCoordinator.GetAsync(path);
            await Problem(otherDetail, HttpStatusCode.Forbidden);

            using var otherClaim = await otherCoordinator.SendAsync(
                HttpMethod.Post, path + "/claim", etag: assignedTag);
            await Problem(otherClaim, HttpStatusCode.Forbidden);

            using var otherQueue =
                await otherCoordinator.GetAsync("/api/v1/requests");
            Assert.Empty((await Body(otherQueue))
                .GetProperty("items").EnumerateArray());

            using var secondClaim = await coordinator.SendAsync(
                HttpMethod.Post, path + "/claim", etag: assignedTag);
            await Problem(secondClaim, HttpStatusCode.Conflict);

            Assert.Equal(400000L, await _api.InspectAsync(db => db.Lots
                .Where(lot => lot.Id == lotId)
                .Select(lot => lot.AvailableG).SingleAsync()));
        }

        [Fact]
        public async Task An_amendment_invalidates_the_old_queue_tag_before_claim()
        {
            using var buyer = await _api.BrowserAsync("buyer");
            using var coordinator = await _api.BrowserAsync("coordinator");
            using var created = await buyer.SendAsync(
                HttpMethod.Post, "/api/v1/requests", Input());
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var id = Id(await Body(created));
            var path = "/api/v1/requests/" + id;
            var oldTag = created.Headers.ETag!.Tag;

            var amendment = Input();
            amendment.Destination = "Updated destination";
            using var updated = await buyer.SendAsync(
                HttpMethod.Patch, path, amendment, oldTag, includeKey: false);
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

            using var staleClaim = await coordinator.SendAsync(
                HttpMethod.Post, path + "/claim", etag: oldTag);
            await Problem(staleClaim, HttpStatusCode.PreconditionFailed);
            Assert.Null(await _api.InspectAsync(db => db.Requests
                .Where(request => request.Id == id)
                .Select(request => request.AssignedCoordinatorId).SingleAsync()));

            using var claim = await coordinator.SendAsync(
                HttpMethod.Post, path + "/claim",
                etag: updated.Headers.ETag!.Tag);
            Assert.Equal(HttpStatusCode.OK, claim.StatusCode);
            Assert.Equal(2,
                (await Body(claim)).GetProperty("revision").GetInt32());
        }

        [Fact]
        public async Task Adapter_uses_the_caller_transaction_and_conditional_version()
        {
            var lotId = await _api.SeedLotAsync();
            using var buyer = await _api.BrowserAsync("buyer");
            using var created = await buyer.SendAsync(
                HttpMethod.Post, "/api/v1/requests", Input(lotId));
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var id = Id(await Body(created));
            byte[] originalVersion;

            await using (var services = _api.Services.CreateAsyncScope())
            {
                var scope = services.ServiceProvider
                    .GetRequiredService<SalesScope>();
                var adapter = services.ServiceProvider
                    .GetRequiredService<ISalesMarketplace>();

                var original = await adapter.RequestAsync(
                    scope, id, CancellationToken.None);
                Assert.NotNull(original);
                originalVersion = original!.Version.ToArray();

                var lot = await adapter.LotAsync(
                    scope, lotId, CancellationToken.None);
                Assert.NotNull(lot);
                Assert.Equal(400000L, lot!.AvailableG);
                Assert.Equal("farmer", lot.FarmLabel);
                Assert.Equal("Private collection gate", lot.PickupPoint);
                Assert.Equal("Private packing instructions", lot.PackingDetails);

                Assert.Null(await adapter.RequestAsync(
                    scope, long.MaxValue, CancellationToken.None));
                Assert.Null(await adapter.LotAsync(
                    scope, long.MaxValue, CancellationToken.None));

                await using var transaction =
                    await scope.Db.Database.BeginTransactionAsync();

                var wrongVersion = originalVersion.ToArray();
                wrongVersion[0] ^= 0xff;

                var stale = await Assert.ThrowsAsync<CommandException>(
                    () => adapter.ClaimAsync(
                        scope, id, Cooperative.PilotId,
                        _api.UserId("coordinator"),
                        wrongVersion, CancellationToken.None));
                Assert.Equal(412, stale.Status);

                var claimed = await adapter.ClaimAsync(
                    scope, id, Cooperative.PilotId,
                    _api.UserId("coordinator"),
                    originalVersion, CancellationToken.None);

                Assert.Equal(_api.UserId("coordinator"),
                    claimed.AssignedCoordinatorId);
                Assert.Equal(original.Revision, claimed.Revision);
                Assert.False(
                    originalVersion.AsSpan().SequenceEqual(claimed.Version));
                Assert.NotNull(scope.Db.Database.CurrentTransaction);

                await transaction.RollbackAsync();
            }

            var stored = await _api.InspectAsync(
                db => db.Requests.AsNoTracking()
                    .SingleAsync(request => request.Id == id));

            Assert.Null(stored.AssignedCoordinatorId);
            Assert.Equal(originalVersion, stored.Version);
            Assert.Equal(400000L, await _api.InspectAsync(db => db.Lots
                .Where(lot => lot.Id == lotId)
                .Select(lot => lot.AvailableG).SingleAsync()));
        }

        private static UpdateRequestDto Input(params long[] lotIds)
        {
            return new UpdateRequestDto
            {
                CropId = MarketplaceApi.CropId,
                GradeId = MarketplaceApi.GradeId,
                RequestedG = 500000,
                Destination = "Private buyer destination",
                DeliveryStartUtc = new DateTime(
                    2030, 1, 11, 8, 0, 0, DateTimeKind.Utc),
                DeliveryEndUtc = new DateTime(
                    2030, 1, 11, 12, 0, 0, DateTimeKind.Utc),
                LotIds = lotIds
            };
        }

        private static long Id(JsonElement detail)
        {
            return long.Parse(
                detail.GetProperty("requestId").GetString()!,
                CultureInfo.InvariantCulture);
        }

        private static Task<JsonElement> Body(HttpResponseMessage response)
        {
            return response.Content.ReadFromJsonAsync<JsonElement>();
        }

        private static async Task Problem(
            HttpResponseMessage response,
            HttpStatusCode status)
        {
            Assert.Equal(status, response.StatusCode);
            var body = await Body(response);
            Assert.Equal((int)status, body.GetProperty("status").GetInt32());
        }
    }
}