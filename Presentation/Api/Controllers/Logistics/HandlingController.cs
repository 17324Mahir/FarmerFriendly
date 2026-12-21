
using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.Services.Logistics;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HarvestBridge.Controllers;

[ApiController]
[Route("api/v1/order-lines/{lineId:long:min(1)}")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class HandlingController(HandlingService service) : ControllerBase
{
    [HttpPost("collection")]
    [Authorize(Policy = ParticipantRoles.TransportOperator)]
    public async Task<IActionResult> Collect(long lineId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] LogisticsEmptyBody? body, CancellationToken ct) =>
        Result(await service.CollectAsync(lineId, Actor, Request.Headers["Idempotency-Key"], ct));

    [HttpPost("storage-intake")]
    [Authorize(Policy = ParticipantRoles.StorageOperator)]
    public async Task<IActionResult> Intake(long lineId, [FromBody] StorageIntakeDto body, CancellationToken ct) =>
        Result(await service.IntakeAsync(lineId, body, Actor, Request.Headers["Idempotency-Key"], ct));

    [HttpPost("storage-release")]
    [Authorize(Policy = ParticipantRoles.StorageOperator)]
    public async Task<IActionResult> Release(long lineId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] LogisticsEmptyBody? body, CancellationToken ct) =>
        Result(await service.ReleaseAsync(lineId, Actor, Request.Headers["Idempotency-Key"], ct));

    [HttpPost("physical-return")]
    [Authorize(Policy = ParticipantRoles.TransportOperator)]
    public async Task<IActionResult> Return(long lineId, [FromBody] PhysicalReturnDto body, CancellationToken ct) =>
        Result(await service.ReturnAsync(lineId, body, Actor, Request.Headers["Idempotency-Key"], ct));

    private CurrentActor Actor => CurrentActor.From(User) ??
        throw new CommandException(401, "authentication_required", "Sign in to continue.");

    private IActionResult Result(CommandResponse result) =>
        StatusCode(result.Status, result.Body);
}
