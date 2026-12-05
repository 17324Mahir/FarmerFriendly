using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using HarvestBridge.Api.Platform.Http;
using HarvestBridge.Api.Platform.Identity;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace HarvestBridge.Api.Modules.Sales;

public sealed class SalesError(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

internal sealed class SalesErrorHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is not SalesError error) return false;
        await ApiProblems.WriteAsync(context, error.Status, error.Code, error.Message);
        return true;
    }
}

public sealed record EmptySalesBody;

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

    public static void RequireVersion(HttpRequest request, byte[] actual)
    {
        var header = request.Headers.IfMatch;
        if (header.Count == 0)
            throw new SalesError(428, "precondition_required", "Supply the ETag from the resource in If-Match.");
        if (header.Count != 1 || header[0] != Tag(actual))
            throw new SalesError(412, "stale_version", "The resource has changed. Reload it and try again.");
    }
}

public static class SalesJson
{
    public static readonly JsonSerializerOptions Options = MakeOptions();
    private static JsonSerializerOptions MakeOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Configure(options);
        return options;
    }

    public static void Configure(JsonSerializerOptions options)
    {
        options.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        options.NumberHandling = JsonNumberHandling.Strict;
        options.Converters.Add(new WholeNumberString());
        options.Converters.Add(new DecimalString());
    }

    private sealed class WholeNumberString : JsonConverter<long>
    {
        public override long Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var value = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
            if (string.IsNullOrEmpty(value) || !value.All(char.IsAsciiDigit) ||
                !long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                throw new JsonException("Use a digit string for identifiers and gram quantities.");
            return number;
        }
        public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
    }

    private sealed class DecimalString : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var value = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
            if (value is null || value.Length is < 4 or > 20 || value[^3] != '.' ||
                !value.AsSpan()[..^3].ContainsOnlyDigits() || !value.AsSpan()[^2..].ContainsOnlyDigits() ||
                !decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
                throw new JsonException("Use a nonnegative decimal string with two places.");
            return amount;
        }
        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString("F2", CultureInfo.InvariantCulture));
    }

    private static bool ContainsOnlyDigits(this ReadOnlySpan<char> value)
    {
        foreach (var digit in value)
            if (!char.IsAsciiDigit(digit)) return false;
        return true;
    }
}

public sealed record SalesResult(int Status, object Body, byte[]? Version = null);

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public abstract class SalesApiController : ControllerBase
{
    protected CurrentActor Actor => CurrentActor.From(User)
        ?? throw new SalesError(401, "authentication_required", "Sign in to continue.");

    protected async Task<IActionResult> Command(string operation, long? target, object body,
        Func<SalesScope, CancellationToken, Task> authorize, Func<SalesScope, CancellationToken, Task<SalesResult>> execute,
        CancellationToken ct, bool requireKey = true)
    {
        var header = Request.Headers["Idempotency-Key"];
        Guid? key = null;
        if (requireKey || header.Count > 0)
        {
            if (header.Count != 1 || !Guid.TryParseExact(header[0], "D", out var id) || id == Guid.Empty)
                throw new SalesError(400, "invalid_submission_key", "Supply a UUID in Idempotency-Key.");
            key = id;
        }
        var commands = HttpContext.RequestServices.GetRequiredService<SalesCommands>();
        var result = await commands.RunAsync(Actor, operation, target, key, body, authorize, execute, ct);
        if (result.Version is not null) Response.Headers.ETag = SalesHttp.Tag(result.Version);
        return StatusCode(result.Status, result.Body);
    }
}
