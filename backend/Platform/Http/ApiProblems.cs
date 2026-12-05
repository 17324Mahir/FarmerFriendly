using System.Diagnostics;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Api.Platform.Http;

internal static class ApiProblems
{
    public static void Enrich(ProblemDetailsContext context)
    {
        var problem = context.ProblemDetails;
        problem.Extensions.TryAdd("traceId", Activity.Current?.Id ?? context.HttpContext.TraceIdentifier);
        problem.Extensions.TryAdd("code", problem.Status switch
        {
            400 => "invalid_request",
            401 => "authentication_required",
            403 => "forbidden",
            404 => "not_found",
            409 => "conflict",
            429 => "rate_limited",
            503 => "database_unavailable",
            _ => "request_failed"
        });
    }

    public static Task WriteAsync(HttpContext context, int status, string code, string title) =>
        Results.Problem(statusCode: status, title: title,
            extensions: new Dictionary<string, object?> { ["code"] = code }).ExecuteAsync(context);

    public static async Task ValidateCsrfAsync(HttpContext context, RequestDelegate next)
    {
        var request = context.Request;
        if (context.GetEndpoint() is not null && request.Path.StartsWithSegments("/api") &&
            !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) ||
              HttpMethods.IsOptions(request.Method) || HttpMethods.IsTrace(request.Method)))
        {
            try
            {
                await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
            }
            catch (AntiforgeryValidationException)
            {
                await WriteAsync(context, 400, "invalid_csrf_token", "Refresh the session and submit its CSRF token.");
                return;
            }
        }
        await next(context);
    }
}
