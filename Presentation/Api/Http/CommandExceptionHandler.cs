using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.Diagnostics;

namespace HarvestBridge.Http;

internal sealed class CommandExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is not CommandException error) return false;
        await ApiProblems.WriteAsync(context, error.Status, error.Code, error.Message);
        return true;
    }
}
