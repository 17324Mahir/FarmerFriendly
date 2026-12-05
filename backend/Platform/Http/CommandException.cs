using Microsoft.AspNetCore.Diagnostics;

namespace HarvestBridge.Api.Platform.Http;

public class CommandException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

internal sealed class CommandExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is not CommandException error) return false;
        await ApiProblems.WriteAsync(context, error.Status, error.Code, error.Message);
        return true;
    }
}
