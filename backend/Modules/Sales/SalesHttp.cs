using System.Buffers.Binary;
using System.Text.Json;
using HarvestBridge.Api.Platform.Http;
using HarvestBridge.Api.Platform.Identity;
using HarvestBridge.Api.Platform.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace HarvestBridge.Api.Modules.Sales;

public sealed class SalesError(int status, string code, string message) : CommandException(status, code, message);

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
    public static JsonSerializerOptions Options => ApiJson.Options;
    public static void Configure(JsonSerializerOptions options) => ApiJson.Configure(options);
}

public sealed record SalesResult(int Status, object Body, byte[]? Version = null) : CommandResponse(Status, Body, Version);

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
        var commands = HttpContext.RequestServices.GetRequiredService<ICommandRunner>();
        var result = await commands.RunAsync(Actor, operation, target, key, body,
            (scope, token) => authorize(scope.Services.GetRequiredService<SalesScope>(), token),
            async (scope, token) => await execute(scope.Services.GetRequiredService<SalesScope>(), token), ct);
        if (result.Version is not null) Response.Headers.ETag = SalesHttp.Tag(result.Version);
        return StatusCode(result.Status, result.Body);
    }
}
