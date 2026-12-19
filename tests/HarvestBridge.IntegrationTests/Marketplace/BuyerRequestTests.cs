using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Marketplace
{
    public class BuyerRequestTests : IAsyncLifetime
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
        public async Task Submission_replays_once_and_never_reserves_stock()
        {
            var lotId = await _api.SeedLotAsync();
            using var buyer = await _api.BrowserAsync("buyer");
            var input = Input(lotId);
            input.Destination = "  Private buyer destination  ";
            input.StorageFrom = new DateOnly(2030, 1, 10);
            input.StorageUntil = new DateOnly(2030, 1, 11);

            using var missingKey = await buyer.SendAsync(
                HttpMethod.Post, "/api/v1/requests", input, includeKey: false);
            await Problem(
                missingKey, HttpStatusCode.BadRequest, "invalid_submission_key");

            var key = Guid.NewGuid();
            using var created = await buyer.SendAsync(
                HttpMethod.Post, "/api/v1/requests", input, key: key);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

            var detail = await Body(created);
            var id = Id(detail);
            var tag = created.Headers.ETag!.Tag;
            Assert.Equal("500000", detail.GetProperty("requestedG").GetString());
            Assert.Equal("Open", detail.GetProperty("status").GetString());
            Assert.Equal(1, detail.GetProperty("revision").GetInt32());
            Assert.Equal("2030-01-10",
                detail.GetProperty("storageFrom").GetString());
            Assert.Equal("2030-01-11",
                detail.GetProperty("storageUntil").GetString());
            Assert.Equal(tag, detail.GetProperty("etag").GetString());
            SafeSource(Assert.Single(
                detail.GetProperty("lots").EnumerateArray()));

            input.Destination = input.Destination.Trim();
            using var replay = await buyer.SendAsync(
                HttpMethod.Post, "/api/v1/requests", input, key: key);
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(id, Id(await Body(replay)));
            Assert.Equal(tag, replay.Headers.ETag!.Tag);
            Assert.Equal(1,
                await _api.InspectAsync(db => db.Requests.CountAsync()));

            var stored = await _api.InspectAsync(
                db => db.Requests.AsNoTracking().SingleAsync());
            Assert.Equal(_api.UserId("buyer"), stored.BuyerId);
            Assert.Equal(Cooperative.PilotId, stored.CooperativeId);
            Assert.Null(stored.AssignedCoordinatorId);
            Assert.Equal(400000L, await Stock(lotId));

            input.RequestedG++;
            using var conflictingReplay = await buyer.SendAsync(
                HttpMethod.Post, "/api/v1/requests", input, key: key);
            await Problem(
                conflictingReplay, HttpStatusCode.Conflict, "idempotency_conflict");

            using var noPreferredSource = await buyer.SendAsync(
                HttpMethod.Post, "/api/v1/requests", Input());
            Assert.Equal(HttpStatusCode.Created, noPreferredSource.StatusCode);
            Assert.Empty((await Body(noPreferredSource))
                .GetProperty("lotIds").EnumerateArray());
            Assert.Equal(400000L, await Stock(lotId));
        }

        [Theory]
        [InlineData("duplicate")]
        [InlineData("grade")]
        [InlineData("withdrawn")]
        [InlineData("sold-out")]
        [InlineData("stock")]
        [InlineData("window")]
        [InlineData("submillisecond")]
        [InlineData("storage-partial")]
        [InlineData("storage-equal")]
        [InlineData("inactive")]
        public async Task Invalid_requests_do_not_persist_or_change_stock(
            string fault)
        {
            var lotId = await _api.SeedLotAsync();
            using var buyer = await _api.BrowserAsync("buyer");
            var input = Input(lotId);

            switch (fault)
            {
                case "duplicate":
                    input.LotIds = new[] { lotId, lotId };
                    break;
                case "grade":
                    input.GradeId = MarketplaceApi.OtherGradeId;
                    break;
                case "withdrawn":
                    input.LotIds = new[]
                    {
                        await _api.SeedLotAsync(publicationState: "Withdrawn")
                    };
                    break;
                case "sold-out":
                    input.LotIds = new[]
                    {
                        await _api.SeedLotAsync(availableG: 0)
                    };
                    break;
                case "stock":
                    input.RequestedG = 0;
                    break;
                case "window":
                    input.DeliveryEndUtc = input.DeliveryStartUtc;
                    break;
                case "submillisecond":
                    input.DeliveryStartUtc = input.DeliveryStartUtc.AddTicks(1);
                    input.DeliveryEndUtc = input.DeliveryStartUtc.AddTicks(1);
                    break;
                case "storage-partial":
                    input.StorageFrom = new DateOnly(2030, 1, 10);
                    break;
                case "storage-equal":
                    input.StorageFrom = input.StorageUntil =
                        new DateOnly(2030, 1, 10);
                    break;
                case "inactive":
                    await _api.InspectAsync(async db =>
                    {
                        (await db.Crops.SingleAsync(
                            crop => crop.Id == input.CropId)).IsActive = false;
                        return await db.SaveChangesAsync();
                    });
                    break;
            }

            using var response = await buyer.SendAsync(
                HttpMethod.Post, "/api/v1/requests", input);
            await Problem(response, HttpStatusCode.BadRequest);
            Assert.Equal(0,
                await _api.InspectAsync(db => db.Requests.CountAsync()));
            Assert.Equal(0,
                await _api.InspectAsync(db => db.RequestLotRefs.CountAsync()));
            Assert.Equal(400000L, await Stock(lotId));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Direct_and_linked_mutations_authorize_before_idempotent_replay(
            bool cancel)
        {
            using var owner = await _api.BrowserAsync("buyer");
            using var stranger = await _api.BrowserAsync("other-buyer");
            using var anonymous = await _api.BrowserAsync();
            using var created = await owner.SendAsync(
                HttpMethod.Post, "/api/v1/requests", Input());
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

            var id = Id(await Body(created));
            var tag = created.Headers.ETag!.Tag;
            var buyerId = _api.UserId("buyer");
            var otherId = _api.UserId("other-buyer");
            var path = "/api/v1/requests/" + id;
            var linked = $"/api/v1/buyers/{buyerId}/requests/{id}";
            var wrongParent = $"/api/v1/buyers/{otherId}/requests/{id}";

            using var wrongRead = await owner.GetAsync(wrongParent);
            await Problem(
                wrongRead, HttpStatusCode.NotFound, "request_not_found");

            using var deniedRead = await stranger.GetAsync(linked);
            await Problem(
                deniedRead, HttpStatusCode.Forbidden, "forbidden");

            using var strangerList = await stranger.GetAsync("/api/v1/requests");
            Assert.Empty((await Body(strangerList))
                .GetProperty("items").EnumerateArray());

            var method = cancel ? HttpMethod.Post : HttpMethod.Patch;
            var suffix = cancel ? "/cancel" : "";
            object? body = cancel ? null : Input();

            using var unsigned = await anonymous.SendAsync(
                method, path + suffix, body, tag);
            Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode);

            using var denied = await stranger.SendAsync(
                method, path + suffix, body, tag);
            await Problem(denied, HttpStatusCode.Forbidden, "forbidden");

            using var mismatched = await owner.SendAsync(
                method, wrongParent + suffix, body, tag);
            await Problem(
                mismatched, HttpStatusCode.NotFound, "request_not_found");

            var key = Guid.NewGuid();
            using var accepted = await owner.SendAsync(
                method, linked + suffix, body, tag, key);
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

            using var deniedReplay = await stranger.SendAsync(
                method, linked + suffix, body, tag, key);
            await Problem(
                deniedReplay, HttpStatusCode.Forbidden, "forbidden");

            using var wrongParentReplay = await owner.SendAsync(
                method, wrongParent + suffix, body, tag, key);
            await Problem(
                wrongParentReplay, HttpStatusCode.NotFound, "request_not_found");
        }

        [Fact]
        public async Task Amendments_replace_references_atomically_and_cancellation_preserves_history()
        {
            var firstLot = await _api.SeedLotAsync();
            var secondLot = await _api.SeedLotAsync("other-farmer");
            var hiddenLot = await _api.SeedLotAsync(
                publicationState: "Withdrawn");
            using var buyer = await _api.BrowserAsync("buyer");

            using var created = await buyer.SendAsync(
                HttpMethod.Post, "/api/v1/requests", Input(firstLot));
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var id = Id(await Body(created));
            var path = "/api/v1/requests/" + id;
            var firstTag = created.Headers.ETag!.Tag;

            await _api.InspectAsync(async db =>
            {
                (await db.Lots.SingleAsync(lot => lot.Id == firstLot))
                    .PublicationState = "Withdrawn";
                return await db.SaveChangesAsync();
            });

            using var historical = await buyer.GetAsync(path);
            var source = Assert.Single((await Body(historical))
                .GetProperty("lots").EnumerateArray());
            Assert.Equal("Withdrawn",
                source.GetProperty("publicationState").GetString());
            SafeSource(source);

            var retained = Input(firstLot);
            retained.Destination = "Updated private destination";
            using var keepReference = await buyer.SendAsync(
                HttpMethod.Patch, path, retained, firstTag, includeKey: false);
            Assert.Equal(HttpStatusCode.OK, keepReference.StatusCode);
            Assert.Equal(2,
                (await Body(keepReference)).GetProperty("revision").GetInt32());
            var secondTag = keepReference.Headers.ETag!.Tag;
            Assert.NotEqual(firstTag, secondTag);

            using var stale = await buyer.SendAsync(
                HttpMethod.Patch, path, Input(secondLot),
                firstTag, includeKey: false);
            await Problem(
                stale, HttpStatusCode.PreconditionFailed, "stale_version");

            using var missingVersion = await buyer.SendAsync(
                HttpMethod.Patch, path, Input(secondLot), includeKey: false);
            await Problem(
                missingVersion, (HttpStatusCode)428, "precondition_required");

            using var invalidReplacement = await buyer.SendAsync(
                HttpMethod.Patch, path, Input(hiddenLot),
                secondTag, includeKey: false);
            await Problem(
                invalidReplacement, HttpStatusCode.BadRequest, "invalid_request");
            Assert.Equal(new[] { firstLot }, await References(id));
            Assert.Equal(2, await _api.InspectAsync(db => db.Requests
                .Where(request => request.Id == id)
                .Select(request => request.Revision).SingleAsync()));

            using var replaced = await buyer.SendAsync(
                HttpMethod.Patch, path, Input(secondLot),
                secondTag, includeKey: false);
            Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
            Assert.Equal(new[] { secondLot }, await References(id));
            var thirdTag = replaced.Headers.ETag!.Tag;
            Assert.Equal(3,
                (await Body(replaced)).GetProperty("revision").GetInt32());

            var key = Guid.NewGuid();
            using var cancelled = await buyer.SendAsync(
                HttpMethod.Post, path + "/cancel", etag: thirdTag, key: key);
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
            var finalView = await Body(cancelled);
            Assert.Equal("Cancelled",
                finalView.GetProperty("status").GetString());
            Assert.Equal(4, finalView.GetProperty("revision").GetInt32());
            Assert.Equal(new[] { secondLot }, await References(id));

            using var replay = await buyer.SendAsync(
                HttpMethod.Post, path + "/cancel", etag: thirdTag, key: key);
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(cancelled.Headers.ETag!.Tag, replay.Headers.ETag!.Tag);

            using var repeated = await buyer.SendAsync(
                HttpMethod.Post, path + "/cancel",
                etag: cancelled.Headers.ETag!.Tag);
            await Problem(
                repeated, HttpStatusCode.Conflict, "request_not_open");
            Assert.Equal(400000L, await Stock(firstLot));
            Assert.Equal(400000L, await Stock(secondLot));
        }

        [Fact]
        public async Task Fulfilled_requests_cannot_be_amended_or_cancelled()
        {
            using var buyer = await _api.BrowserAsync("buyer");
            using var created = await buyer.SendAsync(
                HttpMethod.Post, "/api/v1/requests", Input());
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var id = Id(await Body(created));

            await _api.InspectAsync(async db =>
            {
                (await db.Requests.SingleAsync(request => request.Id == id))
                    .Status = "Fulfilled";
                return await db.SaveChangesAsync();
            });

            var path = "/api/v1/requests/" + id;
            using var current = await buyer.GetAsync(path);
            var tag = current.Headers.ETag!.Tag;

            using var edit = await buyer.SendAsync(
                HttpMethod.Patch, path, Input(), tag);
            await Problem(edit, HttpStatusCode.Conflict, "request_not_open");

            using var cancel = await buyer.SendAsync(
                HttpMethod.Post, path + "/cancel", etag: tag);
            await Problem(cancel, HttpStatusCode.Conflict, "request_not_open");

            Assert.Equal("Fulfilled",
                await _api.InspectAsync(db => db.Requests
                    .Where(request => request.Id == id)
                    .Select(request => request.Status).SingleAsync()));
        }

        [Fact]
        public async Task Buyer_history_paginates_only_owned_requests()
        {
            var ids = await _api.InspectAsync(async db =>
            {
                var rows = Enumerable.Range(0, 51)
                    .Select(index => NewStoredRequest(
                        _api.UserId("buyer"),
                        index % 2 == 0 ? "Open" : "Cancelled"))
                    .ToList();

                db.Requests.AddRange(rows);
                db.Requests.Add(NewStoredRequest(
                    _api.UserId("other-buyer"), "Open"));
                await db.SaveChangesAsync();

                return rows.Select(request => request.Id)
                    .OrderBy(id => id).ToArray();
            });

            using var buyer = await _api.BrowserAsync("buyer");
            using var firstResponse = await buyer.GetAsync("/api/v1/requests");
            Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
            var first = await Body(firstResponse);
            Assert.Equal(ids.Take(50).ToArray(),
                first.GetProperty("items").EnumerateArray()
                    .Select(Id).ToArray());

            var cursor = first.GetProperty("nextCursor").GetString();
            Assert.False(string.IsNullOrWhiteSpace(cursor));

            using var secondResponse = await buyer.GetAsync(
                "/api/v1/requests?cursor=" + Uri.EscapeDataString(cursor!));
            var second = await Body(secondResponse);
            Assert.Equal(ids.Skip(50).ToArray(),
                second.GetProperty("items").EnumerateArray()
                    .Select(Id).ToArray());
            Assert.Equal(JsonValueKind.Null,
                second.GetProperty("nextCursor").ValueKind);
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

        private static BuyerRequest NewStoredRequest(
            int buyerId,
            string status)
        {
            var input = Input();

            return new BuyerRequest
            {
                CooperativeId = Cooperative.PilotId,
                BuyerId = buyerId,
                CropId = input.CropId,
                GradeId = input.GradeId,
                RequestedG = input.RequestedG,
                Destination = input.Destination,
                DeliveryStartUtc = input.DeliveryStartUtc,
                DeliveryEndUtc = input.DeliveryEndUtc,
                Status = status,
                SubmittedAtUtc = new DateTime(
                    2030, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            };
        }

        private Task<long> Stock(long lotId)
        {
            return _api.InspectAsync(db => db.Lots
                .Where(lot => lot.Id == lotId)
                .Select(lot => lot.AvailableG).SingleAsync());
        }

        private Task<long[]> References(long requestId)
        {
            return _api.InspectAsync(db => db.RequestLotRefs
                .Where(reference => reference.RequestId == requestId)
                .OrderBy(reference => reference.LotId)
                .Select(reference => reference.LotId).ToArrayAsync());
        }

        private static void SafeSource(JsonElement source)
        {
            foreach (var field in new[]
            {
                "pickupPoint", "packingDetails", "email", "farmerId",
                "cooperativeId", "version", "etag"
            })
            {
                Assert.False(source.TryGetProperty(field, out _), field);
            }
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
            HttpStatusCode status,
            string? code = null)
        {
            Assert.Equal(status, response.StatusCode);
            var problem = await Body(response);
            Assert.Equal((int)status,
                problem.GetProperty("status").GetInt32());

            if (code is not null)
            {
                Assert.Equal(code, problem.GetProperty("code").GetString());
            }
        }
    }
}