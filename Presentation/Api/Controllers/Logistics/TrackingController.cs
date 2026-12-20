using HarvestBridge.BLL.DTOs.Tracking;
using HarvestBridge.BLL.Services.Tracking;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HarvestBridge.Controllers;

public sealed class EmptyTrackingBody { }

[ApiController]
[Route("api/v1")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class TrackingController(ITrackingService tracking) : ControllerBase
{
    [HttpGet("driver/trips")]
    [Authorize(Policy = ParticipantRoles.Driver)]
    public async Task<IActionResult> DriverTrips([FromQuery] string? cursor, CancellationToken ct) =>
        Ok(await tracking.DriverTripsAsync(Actor, cursor, ct));

    [HttpPost("trips/{tripId:long:min(1)}/tracking-sessions")]
    [Authorize(Policy = ParticipantRoles.Driver)]
    public async Task<IActionResult> Start(long tripId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EmptyTrackingBody? body,
        CancellationToken ct) => Result(await tracking.StartAsync(tripId, Actor, Submission, ct));

    [HttpPost("tracking-sessions/{sessionId:long:min(1)}/end")]
    [Authorize(Policy = ParticipantRoles.Driver)]
    public async Task<IActionResult> End(long sessionId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EmptyTrackingBody? body,
        CancellationToken ct) => Result(await tracking.EndAsync(sessionId, Actor, Submission, ct));

    [HttpPost("tracking-sessions/{sessionId:long:min(1)}/fixes")]
    [Authorize(Policy = ParticipantRoles.Driver)]
    public async Task<IActionResult> Fix(long sessionId, [FromBody] TrackingFixDto input,
        CancellationToken ct) => Result(await tracking.FixAsync(sessionId, input, Actor, ct));

    [HttpGet("trips/{tripId:long:min(1)}/latest-position")]
    [Authorize(Policy = ParticipantRoles.Coordinator)]
    public async Task<IActionResult> Latest(long tripId, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        return Ok(await tracking.LatestAsync(tripId, Actor, ct));
    }

    private CurrentActor Actor => CurrentActor.From(User)
        ?? throw new CommandException(401, "authentication_required", "Sign in to continue.");

    private IReadOnlyList<string?> Submission => Request.Headers["Idempotency-Key"];

    private IActionResult Result(CommandResponse result) =>
        StatusCode(result.Status, result.Body);
}