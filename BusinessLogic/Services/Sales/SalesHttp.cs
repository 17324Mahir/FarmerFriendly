using System.Buffers.Binary;
using System.Text.Json;
using HarvestBridge.DAL.Repositories;
using HarvestBridge.DAL.Serialization;
using Microsoft.AspNetCore.WebUtilities;

namespace HarvestBridge.BLL.Services.Sales;

public sealed class SalesError(int status, string code, string message) : CommandException(status, code, message);

public static class SalesHttp
{
    public static string MakeCursor(long id)
    {
        var bytes = new byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(bytes, id);
        return WebEncoders.Base64UrlEncode(bytes);
    }

    public static long ParseCursor(string? cursor)
    {
        if (cursor is null) return 0;
        if (cursor.Length == 11)
        {
            try
            {
                var bytes = WebEncoders.Base64UrlDecode(cursor);
                if (bytes.Length == sizeof(long) && BinaryPrimitives.ReadInt64BigEndian(bytes) is > 0 and var id)
                    return id;
            }
            catch (FormatException) { }
        }
        throw new SalesError(400, "invalid_cursor", "Supply the cursor from the previous page.");
    }

    public static string Tag(byte[] version) => $"\"{Convert.ToBase64String(version)}\"";

    public static Guid? ParseSubmissionKey(IReadOnlyList<string?> values, bool required = true)
    {
        if (!required && values.Count == 0) return null;
        if (values.Count != 1 || !Guid.TryParseExact(values[0], "D", out var key) || key == Guid.Empty)
            throw new SalesError(400, "invalid_submission_key", "Supply a UUID in Idempotency-Key.");
        return key;
    }

    public static void RequireVersion(IReadOnlyList<string?> header, byte[] actual)
    {
        if (header.Count == 0)
            throw new SalesError(428, "precondition_required", "Supply the ETag from the resource in If-Match.");
        if (header.Count != 1 || header[0] != Tag(actual))
            throw new SalesError(412, "stale_version", "The resource has changed. Reload it and try again.");
    }
}

public static class SalesJson
{
    public static JsonSerializerOptions Options => ApiJson.Options;
    public static void Configure(JsonSerializerOptions options) => ApiJson.Configure(options);
}

public sealed record SalesResult(int Status, object Body, byte[]? Version = null) : CommandResponse(Status, Body, Version);
