
using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.Services.Logistics;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HarvestBridge.Controllers;

[ApiController]
[Route("api/v1/trips/{tripId:long:min(1)}")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class TripLifecycleController(TripLifecycleService service) : ControllerBase
{
    [HttpPost("dispatch")]
    [Authorize(Policy = ParticipantRoles.TransportOperator)]
    public async Task<IActionResult> Dispatch(long tripId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] LogisticsEmptyBody? body, CancellationToken ct) =>
        Result(await service.DispatchAsync(tripId, Actor, Request.Headers["Idempotency-Key"], Request.Headers.IfMatch, ct));

    [HttpPost("complete")]
    [Authorize(Policy = ParticipantRoles.TransportOperator)]
    public async Task<IActionResult> Complete(long tripId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] LogisticsEmptyBody? body, CancellationToken ct) =>
        Result(await service.CompleteAsync(tripId, Actor, Request.Headers["Idempotency-Key"], Request.Headers.IfMatch, ct));

    [HttpPost("cancel")]
    [Authorize(Policy = ParticipantRoles.Coordinator)]
    public async Task<IActionResult> Cancel(long tripId, [FromBody] CancelTripDto body, CancellationToken ct) =>
        Result(await service.CancelAsync(tripId, body, Actor, Request.Headers["Idempotency-Key"], Request.Headers.IfMatch, ct));

    private CurrentActor Actor => CurrentActor.From(User) ??
        throw new CommandException(401, "authentication_required", "Sign in to continue.");

    private IActionResult Result(CommandResponse result)
    {
        if (result.Version is not null)
            Response.Headers.ETag = MarketplaceHttp.Tag(result.Version);

        return StatusCode(result.Status, result.Body);
    }
}
