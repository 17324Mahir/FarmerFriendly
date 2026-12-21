using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Marketplace
{
    public class LotHttpTests : IAsyncLifetime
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
        public async Task Public_crop_catalogue_includes_only_active_crops_and_grades()
        {
            await _api.InspectAsync(async db =>
            {
                db.Crops.Add(new Crop
                {
                    Id = 3,
                    Name = "Inactive crop",
                    IsActive = false
                });
                db.Grades.AddRange(
                    new Grade
                    {
                        Id = 3,
                        CropId = MarketplaceApi.CropId,
                        Code = "B",
                        IsActive = false
                    },
                    new Grade
                    {
                        Id = 4,
                        CropId = 3,
                        Code = "A",
                        IsActive = true
                    });
                await db.SaveChangesAsync();
                return true;
            });

            using var visitor = await _api.BrowserAsync();
            using var response = await visitor.GetAsync("/api/v1/crops");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var crops = (await Body(response)).EnumerateArray().ToArray();
            Assert.DoesNotContain(crops, crop => long.Parse(
                crop.GetProperty("cropId").GetString()!, CultureInfo.InvariantCulture) == 3);

            var tomatoes = Assert.Single(
                crops,
                crop => long.Parse(
                    crop.GetProperty("cropId").GetString()!, CultureInfo.InvariantCulture) ==
                    MarketplaceApi.CropId);
            var grades = tomatoes.GetProperty("grades").EnumerateArray().ToArray();
            Assert.Single(grades);
            Assert.Equal(
                MarketplaceApi.GradeId,
                long.Parse(grades[0].GetProperty("gradeId").GetString()!, CultureInfo.InvariantCulture));
            Assert.Equal("A", grades[0].GetProperty("gradeCode").GetString());
        }

        [Fact]
        public async Task Publication_replays_once_and_public_responses_exclude_owner_details()
        {
            using var farmer = await _api.BrowserAsync("farmer");
            using var visitor = await _api.BrowserAsync();
            var input = PublishInput();
            input.PickupPoint = "  Private collection gate  ";
            input.PackingDetails = "  Private packing instructions  ";

            using var missingKey = await farmer.SendAsync(
                HttpMethod.Post, "/api/v1/lots", input, includeKey: false);
            await AssertProblem(
                missingKey, HttpStatusCode.BadRequest, "invalid_submission_key");

            var key = Guid.NewGuid();
            using var created = await farmer.SendAsync(
                HttpMethod.Post, "/api/v1/lots", input, key: key);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var ownerView = await Body(created);
            var id = ownerView.GetProperty("lotId").GetString()!;
            var etag = created.Headers.ETag!.Tag;
            Assert.Equal("400000", ownerView.GetProperty("availableG").GetString());
            Assert.Equal(80.00m, decimal.Parse(
                ownerView.GetProperty("pricePerKg").GetString()!,
                CultureInfo.InvariantCulture));
            Assert.Equal("Private collection gate",
                ownerView.GetProperty("pickupPoint").GetString());
            Assert.Equal(etag, ownerView.GetProperty("etag").GetString());

            input.PickupPoint = input.PickupPoint.Trim();
            input.PackingDetails = input.PackingDetails!.Trim();
            using var replay = await farmer.SendAsync(
                HttpMethod.Post, "/api/v1/lots", input, key: key);
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(id, (await Body(replay)).GetProperty("lotId").GetString());
            Assert.Equal(etag, replay.Headers.ETag!.Tag);
            Assert.Equal(1, await _api.InspectAsync(db => db.Lots.CountAsync()));

            input.AvailableG = 399000;
            using var reused = await farmer.SendAsync(
                HttpMethod.Post, "/api/v1/lots", input, key: key);
            await AssertProblem(
                reused, HttpStatusCode.Conflict, "idempotency_conflict");

            using var catalogue = await visitor.GetAsync("/api/v1/lots");
            Assert.Equal(HttpStatusCode.OK, catalogue.StatusCode);
            var summary = Assert.Single((await Body(catalogue))
                .GetProperty("items").EnumerateArray());
            Assert.Equal(id, summary.GetProperty("lotId").GetString());
            AssertPublicSummary(summary);

            using var detail = await visitor.GetAsync("/api/v1/lots/" + id);
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
            Assert.Null(detail.Headers.ETag);
            AssertPublicSummary(await Body(detail));

            using var ownerDetail = await farmer.GetAsync("/api/v1/lots/" + id);
            Assert.Equal(HttpStatusCode.OK, ownerDetail.StatusCode);
            Assert.Equal(etag, ownerDetail.Headers.ETag!.Tag);
            Assert.True(ownerDetail.Headers.CacheControl?.NoStore);
            Assert.Equal("Private packing instructions",
                (await Body(ownerDetail)).GetProperty("packingDetails").GetString());
        }

        [Theory]
        [InlineData("ProduceAdvance", "0.00", 400)]
        [InlineData("ProduceAdvance", "100.01", 400)]
        [InlineData("ProduceAdvance", null, 400)]
        [InlineData("ProduceAdvance", "100.00", 201)]
        [InlineData("CashOnDelivery", "10.00", 400)]
        [InlineData("FreightOnlyAdvance", "10.00", 400)]
        public async Task Publication_enforces_payment_percentages(
            string term,
            string? percentage,
            int expectedStatus)
        {
            using var farmer = await _api.BrowserAsync("farmer");
            var input = PublishInput();
            input.PaymentTerm = term;
            input.AdvancePercent = percentage is null
                ? null
                : decimal.Parse(percentage, CultureInfo.InvariantCulture);

            using var response = await farmer.SendAsync(
                HttpMethod.Post, "/api/v1/lots", input);
            Assert.Equal(expectedStatus, (int)response.StatusCode);
            Assert.Equal(expectedStatus == 201 ? 1 : 0,
                await _api.InspectAsync(db => db.Lots.CountAsync()));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Direct_and_linked_changes_check_owner_and_parent_before_replay(
            bool withdraw)
        {
            var id = await _api.SeedLotAsync();
            var farmerId = _api.UserId("farmer");
            var otherFarmerId = _api.UserId("other-farmer");
            using var owner = await _api.BrowserAsync("farmer");
            using var stranger = await _api.BrowserAsync("other-farmer");
            using var anonymous = await _api.BrowserAsync();
            using var read = await owner.GetAsync("/api/v1/lots/" + id);
            var etag = read.Headers.ETag!.Tag;
            var method = withdraw ? HttpMethod.Post : HttpMethod.Patch;
            var suffix = withdraw ? "/withdraw" : "";
            object? input = withdraw ? null : EditInput(350000);
            var direct = "/api/v1/lots/" + id + suffix;
            var linked = $"/api/v1/farmers/{farmerId}/lots/{id}{suffix}";
            var wrongParent = $"/api/v1/farmers/{otherFarmerId}/lots/{id}{suffix}";

            using var unsigned = await anonymous.SendAsync(
                method, direct, input, etag);
            await AssertProblem(unsigned, HttpStatusCode.Unauthorized);

            using var deniedDirect = await stranger.SendAsync(
                method, direct, input, etag);
            await AssertProblem(
                deniedDirect, HttpStatusCode.Forbidden, "forbidden");

            using var deniedLinked = await stranger.SendAsync(
                method, linked, input, etag);
            await AssertProblem(
                deniedLinked, HttpStatusCode.Forbidden, "forbidden");

            using var mismatched = await owner.SendAsync(
                method, wrongParent, input, etag);
            await AssertProblem(
                mismatched, HttpStatusCode.NotFound, "not_found");

            var key = Guid.NewGuid();
            using var accepted = await owner.SendAsync(
                method, linked, input, etag, key);
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

            using var deniedReplay = await stranger.SendAsync(
                method, linked, input, etag, key);
            await AssertProblem(
                deniedReplay, HttpStatusCode.Forbidden, "forbidden");

            using var mismatchedReplay = await owner.SendAsync(
                method, wrongParent, input, etag, key);
            await AssertProblem(
                mismatchedReplay, HttpStatusCode.NotFound, "not_found");
        }

        [Fact]
        public async Task Stock_edits_reject_stale_versions_and_only_commercial_changes_raise_revision()
        {
            var id = await _api.SeedLotAsync();
            using var farmer = await _api.BrowserAsync("farmer");
            using var visitor = await _api.BrowserAsync();
            var path = "/api/v1/lots/" + id;
            using var original = await farmer.GetAsync(path);
            var firstTag = original.Headers.ETag!.Tag;

            using var missingVersion = await farmer.SendAsync(
                HttpMethod.Patch, path, EditInput(300000), includeKey: false);
            await AssertProblem(
                missingVersion, (HttpStatusCode)428, "precondition_required");

            using var stockEdit = await farmer.SendAsync(
                HttpMethod.Patch, path, EditInput(300000),
                firstTag, includeKey: false);
            Assert.Equal(HttpStatusCode.OK, stockEdit.StatusCode);
            var stockView = await Body(stockEdit);
            var stockTag = stockEdit.Headers.ETag!.Tag;
            Assert.NotEqual(firstTag, stockTag);
            Assert.Equal(1, stockView.GetProperty("offerRevision").GetInt32());
            Assert.Equal("300000", stockView.GetProperty("availableG").GetString());

            using var stale = await farmer.SendAsync(
                HttpMethod.Patch, path, EditInput(250000),
                firstTag, includeKey: false);
            await AssertProblem(
                stale, HttpStatusCode.PreconditionFailed, "stale_version");
            Assert.Equal(300000L,
                await _api.InspectAsync(db => db.Lots
                    .Where(lot => lot.Id == id)
                    .Select(lot => lot.AvailableG).SingleAsync()));

            using var commercialEdit = await farmer.SendAsync(
                HttpMethod.Patch, path, EditInput(300000, 81.00m),
                stockTag, includeKey: false);
            Assert.Equal(HttpStatusCode.OK, commercialEdit.StatusCode);
            Assert.Equal(2,
                (await Body(commercialEdit)).GetProperty("offerRevision").GetInt32());

            using var soldOut = await farmer.SendAsync(
                HttpMethod.Patch, path, EditInput(0, 81.00m),
                commercialEdit.Headers.ETag!.Tag, includeKey: false);
            Assert.Equal(HttpStatusCode.OK, soldOut.StatusCode);
            var soldOutView = await Body(soldOut);
            Assert.Equal("0", soldOutView.GetProperty("availableG").GetString());
            Assert.Equal("Published",
                soldOutView.GetProperty("publicationState").GetString());
            Assert.Equal(2, soldOutView.GetProperty("offerRevision").GetInt32());

            using var catalogue = await visitor.GetAsync("/api/v1/lots");
            Assert.Empty((await Body(catalogue))
                .GetProperty("items").EnumerateArray());

            using var history = await farmer.GetAsync(
                $"/api/v1/farmers/{_api.UserId("farmer")}/lots");
            var item = Assert.Single((await Body(history))
                .GetProperty("items").EnumerateArray());
            Assert.Equal(id.ToString(CultureInfo.InvariantCulture),
                item.GetProperty("lotId").GetString());
            Assert.Equal(soldOut.Headers.ETag!.Tag,
                item.GetProperty("etag").GetString());
        }

        [Fact]
        public async Task Withdrawal_is_terminal_and_preserves_stock_and_stored_request_references()
        {
            var id = await _api.SeedLotAsync();
            var requestId = await _api.InspectAsync(async db =>
            {
                var request = new BuyerRequest
                {
                    CooperativeId = Cooperative.PilotId,
                    BuyerId = _api.UserId("buyer"),
                    CropId = MarketplaceApi.CropId,
                    GradeId = MarketplaceApi.GradeId,
                    RequestedG = 500000,
                    Destination = "Buyer destination",
                    DeliveryStartUtc = new DateTime(
                        2030, 1, 11, 8, 0, 0, DateTimeKind.Utc),
                    DeliveryEndUtc = new DateTime(
                        2030, 1, 11, 12, 0, 0, DateTimeKind.Utc),
                    SubmittedAtUtc = new DateTime(
                        2030, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                };
                db.Requests.Add(request);
                await db.SaveChangesAsync();

                db.RequestLotRefs.Add(new RequestLotRef
                {
                    RequestId = request.Id,
                    LotId = id
                });
                await db.SaveChangesAsync();
                return request.Id;
            });

            using var farmer = await _api.BrowserAsync("farmer");
            using var visitor = await _api.BrowserAsync();
            var path = "/api/v1/lots/" + id;
            using var original = await farmer.GetAsync(path);
            var firstTag = original.Headers.ETag!.Tag;
            var key = Guid.NewGuid();

            using var withdrawn = await farmer.SendAsync(
                HttpMethod.Post, path + "/withdraw", etag: firstTag, key: key);
            Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
            var view = await Body(withdrawn);
            var withdrawnTag = withdrawn.Headers.ETag!.Tag;
            Assert.Equal("Withdrawn",
                view.GetProperty("publicationState").GetString());
            Assert.Equal("400000", view.GetProperty("availableG").GetString());
            Assert.NotEqual(firstTag, withdrawnTag);

            var linkedPath =
                $"/api/v1/farmers/{_api.UserId("farmer")}/lots/{id}";
            using var replay = await farmer.SendAsync(
                HttpMethod.Post, linkedPath + "/withdraw",
                etag: firstTag, key: key);
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(withdrawnTag, replay.Headers.ETag!.Tag);

            using var secondWithdrawal = await farmer.SendAsync(
                HttpMethod.Post, path + "/withdraw", etag: withdrawnTag);
            await AssertProblem(
                secondWithdrawal, HttpStatusCode.Conflict, "lot_withdrawn");

            using var edit = await farmer.SendAsync(
                HttpMethod.Patch, path, EditInput(450000), withdrawnTag);
            await AssertProblem(
                edit, HttpStatusCode.Conflict, "lot_withdrawn");

            using var publicRead = await visitor.GetAsync(path);
            await AssertProblem(
                publicRead, HttpStatusCode.NotFound, "not_found");

            using var ownerRead = await farmer.GetAsync(linkedPath);
            Assert.Equal(HttpStatusCode.OK, ownerRead.StatusCode);
            Assert.Equal("Withdrawn",
                (await Body(ownerRead)).GetProperty("publicationState").GetString());

            Assert.True(await _api.InspectAsync(db => db.RequestLotRefs
                .AnyAsync(link =>
                    link.RequestId == requestId && link.LotId == id)));

            Assert.Equal(400000L, await _api.InspectAsync(db => db.Lots
                .Where(lot => lot.Id == id)
                .Select(lot => lot.AvailableG).SingleAsync()));
        }

        [Fact]
        public async Task Catalogue_pages_equal_pickup_times_without_skips_and_uses_overlap_bounds()
        {
            var ids = new List<long>();

            for (var index = 0; index < 51; index++)
            {
                ids.Add(await _api.SeedLotAsync());
            }

            await _api.SeedLotAsync(availableG: 0);
            await _api.SeedLotAsync(publicationState: "Withdrawn");

            using var visitor = await _api.BrowserAsync();
            var filter = $"/api/v1/lots?cropId={MarketplaceApi.CropId}" +
                $"&gradeId={MarketplaceApi.GradeId}" +
                "&pickupFromUtc=2030-01-10T09:00:00Z" +
                "&pickupUntilUtc=2030-01-10T11:00:00Z";

            using var firstResponse = await visitor.GetAsync(filter);
            Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
            var first = await Body(firstResponse);
            var firstIds = ReadIds(first);
            Assert.Equal(ids.Take(50).ToArray(), firstIds);

            var cursor = first.GetProperty("nextCursor").GetString();
            Assert.False(string.IsNullOrEmpty(cursor));

            using var secondResponse = await visitor.GetAsync(
                filter + "&cursor=" + Uri.EscapeDataString(cursor!));
            Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
            var second = await Body(secondResponse);
            Assert.Equal(ids.Skip(50).ToArray(), ReadIds(second));
            Assert.Equal(JsonValueKind.Null,
                second.GetProperty("nextCursor").ValueKind);

            using var startsAtEnd = await visitor.GetAsync(
                "/api/v1/lots?pickupFromUtc=2030-01-10T12:00:00Z");
            Assert.Empty((await Body(startsAtEnd))
                .GetProperty("items").EnumerateArray());

            using var endsAtStart = await visitor.GetAsync(
                "/api/v1/lots?pickupUntilUtc=2030-01-10T08:00:00Z");
            Assert.Empty((await Body(endsAtStart))
                .GetProperty("items").EnumerateArray());
        }

        [Theory]
        [InlineData("cursor=not-a-cursor")]
        [InlineData("cropId=0")]
        [InlineData("pickupFromUtc=2030-01-10T12:00:00Z&pickupUntilUtc=2030-01-10T08:00:00Z")]
        [InlineData("pickupFromUtc=2030-01-10T08:00:00")]
        public async Task Malformed_catalogue_filters_return_bad_request(
            string query)
        {
            using var visitor = await _api.BrowserAsync();
            using var response = await visitor.GetAsync("/api/v1/lots?" + query);
            await AssertProblem(response, HttpStatusCode.BadRequest);
        }

        private static PublishLotDto PublishInput()
        {
            return new PublishLotDto
            {
                CropId = MarketplaceApi.CropId,
                GradeId = MarketplaceApi.GradeId,
                AvailableG = 400000,
                PricePerKg = 80.00m,
                PaymentTerm = "CashOnDelivery",
                PickupPoint = "Private collection gate",
                PickupStartUtc = new DateTime(
                    2030, 1, 10, 8, 0, 0, DateTimeKind.Utc),
                PickupEndUtc = new DateTime(
                    2030, 1, 10, 12, 0, 0, DateTimeKind.Utc),
                PackingDetails = "Private packing instructions"
            };
        }

        private static EditLotDto EditInput(
            long availableG,
            decimal price = 80.00m)
        {
            var original = PublishInput();

            return new EditLotDto
            {
                CropId = original.CropId,
                GradeId = original.GradeId,
                AvailableG = availableG,
                PricePerKg = price,
                PaymentTerm = original.PaymentTerm,
                PickupPoint = original.PickupPoint,
                PickupStartUtc = original.PickupStartUtc,
                PickupEndUtc = original.PickupEndUtc,
                PackingDetails = original.PackingDetails
            };
        }

        private static long[] ReadIds(JsonElement page)
        {
            return page.GetProperty("items").EnumerateArray()
                .Select(item => long.Parse(
                    item.GetProperty("lotId").GetString()!,
                    CultureInfo.InvariantCulture))
                .ToArray();
        }

        private static void AssertPublicSummary(JsonElement item)
        {
            foreach (var field in new[]
            {
                "pickupPoint", "packingDetails", "etag", "version",
                "email", "farmer", "grade", "offerRevision", "publishedAtUtc"
            })
            {
                Assert.False(item.TryGetProperty(field, out _), field);
            }

            Assert.Equal("Test tomatoes", item.GetProperty("cropName").GetString());
            Assert.Equal("A", item.GetProperty("gradeCode").GetString());
        }

        private static Task<JsonElement> Body(HttpResponseMessage response)
        {
            return response.Content.ReadFromJsonAsync<JsonElement>();
        }

        private static async Task AssertProblem(
            HttpResponseMessage response,
            HttpStatusCode status,
            string? code = null)
        {
            Assert.Equal(status, response.StatusCode);
            Assert.Equal("application/problem+json",
                response.Content.Headers.ContentType?.MediaType);

            var problem = await Body(response);
            Assert.Equal((int)status, problem.GetProperty("status").GetInt32());

            if (code is not null)
            {
                Assert.Equal(code, problem.GetProperty("code").GetString());
            }
        }
    }
}
