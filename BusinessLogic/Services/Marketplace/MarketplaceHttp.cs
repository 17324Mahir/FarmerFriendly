using System.Buffers.Binary;
using System.Text.Json;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using HarvestBridge.DAL.Serialization;
using Microsoft.AspNetCore.WebUtilities;

namespace HarvestBridge.BLL.Services.Marketplace
{
    public static class MarketplaceHttp
    {
        private static readonly JsonSerializerOptions InputJson = CreateInputJson();

        public static string Tag(byte[] version)
        {
            return $"\"{Convert.ToBase64String(version)}\"";
        }

        public static Guid? ParseSubmissionKey(
            IReadOnlyList<string?> values,
            bool required = true)
        {
            if (!required && values.Count == 0)
            {
                return null;
            }

            if (values.Count != 1 ||
                !Guid.TryParseExact(values[0], "D", out var key) ||
                key == Guid.Empty)
            {
                throw Invalid(
                    "Supply a UUID in Idempotency-Key.",
                    "invalid_submission_key");
            }

            return key;
        }

        public static void RequireVersion(
            IReadOnlyList<string?> headers,
            byte[] actual)
        {
            if (headers.Count == 0)
            {
                throw new CommandException(
                    428,
                    "precondition_required",
                    "Supply the resource ETag in If-Match.");
            }

            if (headers.Count != 1 || headers[0] != Tag(actual))
            {
                throw new CommandException(
                    412,
                    "stale_version",
                    "The resource has changed. Reload it and try again.");
            }
        }

        public static string MakeIdCursor(long id)
        {
            Positive(id, "cursor ID");

            var bytes = new byte[sizeof(long)];
            BinaryPrimitives.WriteInt64BigEndian(bytes, id);

            return WebEncoders.Base64UrlEncode(bytes);
        }

        public static long ParseIdCursor(string? cursor)
        {
            if (string.IsNullOrEmpty(cursor))
            {
                return 0;
            }

            var bytes = DecodeCursor(cursor, 11, sizeof(long));
            var id = BinaryPrimitives.ReadInt64BigEndian(bytes);

            if (id <= 0)
            {
                throw InvalidCursor();
            }

            return id;
        }

        public static string MakeLotCursor(
            DateTime pickupStartUtc,
            long lotId)
        {
            Positive(lotId, "lot ID");

            var utc = NormalizeUtc(pickupStartUtc, "pickup start");
            var bytes = new byte[sizeof(long) * 2];

            BinaryPrimitives.WriteInt64BigEndian(
                bytes.AsSpan(0, sizeof(long)),
                utc.Ticks);

            BinaryPrimitives.WriteInt64BigEndian(
                bytes.AsSpan(sizeof(long), sizeof(long)),
                lotId);

            return WebEncoders.Base64UrlEncode(bytes);
        }

        public static (DateTime? PickupStartUtc, long? LotId) ParseLotCursor(
            string? cursor)
        {
            if (string.IsNullOrEmpty(cursor))
            {
                return (null, null);
            }

            var bytes = DecodeCursor(cursor, 22, sizeof(long) * 2);

            var ticks = BinaryPrimitives.ReadInt64BigEndian(
                bytes.AsSpan(0, sizeof(long)));

            var id = BinaryPrimitives.ReadInt64BigEndian(
                bytes.AsSpan(sizeof(long), sizeof(long)));

            if (ticks < DateTime.MinValue.Ticks ||
                ticks > DateTime.MaxValue.Ticks ||
                ticks % TimeSpan.TicksPerMillisecond != 0 ||
                id <= 0)
            {
                throw InvalidCursor();
            }

            return (new DateTime(ticks, DateTimeKind.Utc), id);
        }

        public static DateTime NormalizeUtc(DateTime value, string field)
        {
            if (value.Kind != DateTimeKind.Utc)
            {
                throw Invalid($"Use a UTC timestamp for {field}.");
            }

            var ticks = value.Ticks -
                value.Ticks % TimeSpan.TicksPerMillisecond;

            return new DateTime(ticks, DateTimeKind.Utc);
        }

        public static DateTime? ParseUtcFilter(string? value, string field)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            try
            {
                var json = JsonSerializer.Serialize(value.Trim());
                var timestamp = JsonSerializer.Deserialize<DateTime>(json, InputJson);

                return NormalizeUtc(timestamp, field);
            }
            catch (JsonException)
            {
                throw Invalid(
                    $"Supply an ISO timestamp with an explicit timezone for {field}.",
                    "invalid_filter");
            }
        }

        public static string RequiredText(
            string? value,
            int maxLength,
            string field)
        {
            var text = value?.Trim();

            if (string.IsNullOrWhiteSpace(text) || text.Length > maxLength)
            {
                throw Invalid(
                    $"{field} is required and must not exceed {maxLength} characters.");
            }

            return text;
        }

        public static string? OptionalText(
            string? value,
            int maxLength,
            string field)
        {
            var text = value?.Trim();

            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            if (text.Length > maxLength)
            {
                throw Invalid(
                    $"{field} must not exceed {maxLength} characters.");
            }

            return text;
        }

        public static void Positive(long value, string field)
        {
            if (value <= 0)
            {
                throw Invalid($"Supply a positive {field}.");
            }
        }

        public static void RequireRole(CurrentActor actor, string role)
        {
            if (actor.UserId <= 0 ||
                actor.CooperativeId <= 0 ||
                actor.Role != role)
            {
                throw new CommandException(
                    403,
                    "forbidden",
                    "Access denied.");
            }
        }

        public static CommandException Invalid(
            string message,
            string code = "invalid_request")
        {
            return new CommandException(400, code, message);
        }

        private static byte[] DecodeCursor(
            string cursor,
            int expectedLength,
            int expectedByteCount)
        {
            if (cursor.Length != expectedLength)
            {
                throw InvalidCursor();
            }

            try
            {
                var bytes = WebEncoders.Base64UrlDecode(cursor);

                if (bytes.Length != expectedByteCount ||
                    WebEncoders.Base64UrlEncode(bytes) != cursor)
                {
                    throw InvalidCursor();
                }

                return bytes;
            }
            catch (FormatException)
            {
                throw InvalidCursor();
            }
        }

        private static CommandException InvalidCursor()
        {
            return Invalid(
                "Supply the cursor returned by the previous page.",
                "invalid_cursor");
        }

        private static JsonSerializerOptions CreateInputJson()
        {
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            ApiJson.Configure(options);
            return options;
        }
    }
}
