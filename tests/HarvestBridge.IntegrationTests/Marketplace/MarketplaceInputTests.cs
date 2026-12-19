
using System.Buffers.Binary;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.WebUtilities;

namespace HarvestBridge.IntegrationTests.Marketplace
{
    public class MarketplaceInputTests
    {
        [Fact]
        public void Query_timestamps_normalize_offsets_and_keep_database_precision()
        {
            var timestamp = MarketplaceHttp.ParseUtcFilter(
                "2030-01-10T14:15:16.1234567+06:00",
                "pickupFromUtc");

            Assert.Equal(
                new DateTime(
                    2030, 1, 10, 8, 15, 16, 123, DateTimeKind.Utc),
                timestamp);

            Assert.Equal(DateTimeKind.Utc, timestamp!.Value.Kind);
        }

        [Theory]
        [InlineData("2030-01-10T08:15:16")]
        [InlineData("not-a-timestamp")]
        [InlineData("2030-99-99T08:15:16Z")]
        public void Invalid_query_timestamps_return_a_client_error(
            string text)
        {
            var error = Assert.Throws<CommandException>(
                () => MarketplaceHttp.ParseUtcFilter(text, "pickupFromUtc"));

            Assert.Equal(400, error.Status);
            Assert.Equal("invalid_filter", error.Code);
        }

        [Fact]
        public void Cursors_preserve_large_ids_and_equal_pickup_timestamps()
        {
            var idCursor = MarketplaceHttp.MakeIdCursor(long.MaxValue);
            Assert.Equal(
                long.MaxValue,
                MarketplaceHttp.ParseIdCursor(idCursor));

            var pickup = new DateTime(
                2030, 1, 10, 8, 15, 16, 123, DateTimeKind.Utc);

            var lotCursor = MarketplaceHttp.MakeLotCursor(
                pickup, long.MaxValue);

            var after = MarketplaceHttp.ParseLotCursor(lotCursor);

            Assert.Equal(pickup, after.PickupStartUtc);
            Assert.Equal(long.MaxValue, after.LotId);
        }

        [Theory]
        [InlineData("bad")]
        [InlineData("!!!!!!!!!!!")]
        [InlineData("AAAAAAAAAAA")]
        [InlineData("__________8")]
        public void Malformed_or_nonpositive_id_cursors_return_a_client_error(
            string cursor)
        {
            var error = Assert.Throws<CommandException>(
                () => MarketplaceHttp.ParseIdCursor(cursor));

            Assert.Equal(400, error.Status);
            Assert.Equal("invalid_cursor", error.Code);
        }

        [Fact]
        public void Out_of_range_or_submillisecond_lot_cursors_return_a_client_error()
        {
            foreach (var ticks in new[]
            {
                -1L,
                DateTime.MaxValue.Ticks + 1,
                new DateTime(
                    2030, 1, 10, 0, 0, 0, DateTimeKind.Utc).Ticks + 1
            })
            {
                var bytes = new byte[16];

                BinaryPrimitives.WriteInt64BigEndian(
                    bytes.AsSpan(0, 8), ticks);

                BinaryPrimitives.WriteInt64BigEndian(
                    bytes.AsSpan(8, 8), 1);

                var cursor = WebEncoders.Base64UrlEncode(bytes);

                var error = Assert.Throws<CommandException>(
                    () => MarketplaceHttp.ParseLotCursor(cursor));

                Assert.Equal(400, error.Status);
                Assert.Equal("invalid_cursor", error.Code);
            }
        }

        [Fact]
        public void Version_check_requires_one_exact_strong_etag()
        {
            var version = new byte[] { 0, 0, 0, 0, 0, 0, 0, 7 };
            var tag = MarketplaceHttp.Tag(version);

            MarketplaceHttp.RequireVersion(new[] { tag }, version);

            var missing = Assert.Throws<CommandException>(
                () => MarketplaceHttp.RequireVersion(
                    Array.Empty<string?>(), version));

            Assert.Equal(428, missing.Status);

            foreach (var headers in new IReadOnlyList<string?>[]
            {
                new[] { "W/" + tag },
                new[] { "*" },
                new[] { tag, tag },
                new[] { "\"different\"" }
            })
            {
                var stale = Assert.Throws<CommandException>(
                    () => MarketplaceHttp.RequireVersion(headers, version));

                Assert.Equal(412, stale.Status);
            }
        }
    }
}