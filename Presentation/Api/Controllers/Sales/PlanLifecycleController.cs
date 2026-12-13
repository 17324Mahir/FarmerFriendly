using HarvestBridge.BLL.DTOs.Sales;
using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.DAL.Model;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Controllers;

[ApiController]
[Authorize(Policy = ParticipantRoles.Coordinator)]
[Route("api/v1/plans/{id:long:min(1)}")]
public sealed class PlanLifecycleController(OrdersService orders) : SalesApiController
{
    [HttpPost("confirm")]
    public async Task<IActionResult> Confirm(long id, ConfirmCommand command, CancellationToken ct) =>
        Result(await orders.ConfirmAsync(id, command, Actor, SubmissionHeaders, VersionHeaders, ct));

    [HttpPost("cancel")]
    public async Task<IActionResult> Cancel(long id, CancelCommand command, CancellationToken ct) =>
        Result(await orders.CancelAsync(id, command, Actor, SubmissionHeaders, VersionHeaders, ct));

    [HttpPost("resolutions")]
    public async Task<IActionResult> Resolve(long id, ResolutionCommand command, CancellationToken ct) =>
        Result(await orders.ResolveAsync(id, command, Actor, SubmissionHeaders, VersionHeaders, ct));
}
