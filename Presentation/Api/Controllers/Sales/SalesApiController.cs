using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Controllers;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public abstract class SalesApiController : ControllerBase
{
    protected CurrentActor Actor => CurrentActor.From(User)
        ?? throw new SalesError(401, "authentication_required", "Sign in to continue.");

    protected IReadOnlyList<string?> SubmissionHeaders => Request.Headers["Idempotency-Key"];
    protected IReadOnlyList<string?> VersionHeaders => Request.Headers.IfMatch;

    protected IActionResult Result(CommandResponse result)
    {
        if (result.Version is not null) Response.Headers.ETag = SalesHttp.Tag(result.Version);
        return StatusCode(result.Status, result.Body);
    }
}
