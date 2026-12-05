using System.ComponentModel.DataAnnotations;
using HarvestBridge.Api.Modules.Sales.Planning;
using HarvestBridge.Api.Platform.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Api.Modules.Sales.Orders;

public sealed record ConfirmCommand([Range(1, int.MaxValue)] int Round);
public sealed record CancelCommand([Required, MaxLength(500)] string Reason);
public sealed record ResolutionEvidence([Range(1, long.MaxValue)] long OrderLineId, [Required, MaxLength(32)] string Kind);
public sealed record ResolutionCommand([Required, MaxLength(500)] string Reason, [Required, MaxLength(240)] string Action,
    [Required] ResolutionEvidence Evidence);

[ApiController]
[Authorize(Policy = ParticipantRoles.Coordinator)]
[Route("api/v1/plans/{id:long:min(1)}")]
public sealed class PlanLifecycleController : SalesApiController
{
    [HttpPost("confirm")]
    public Task<IActionResult> Confirm(long id, ConfirmCommand command, CancellationToken ct) =>
        WithPlan(id, "confirm-plan", command, (scope, plan, token) =>
            Confirmation.ConfirmAsync(scope, plan, command.Round, Actor, token), ct);

    [HttpPost("cancel")]
    public Task<IActionResult> Cancel(long id, CancelCommand command, CancellationToken ct)
    {
        command = command with { Reason = command.Reason.Trim() };
        return WithPlan(id, "cancel-plan", command, (scope, plan, token) =>
            OrderLifecycle.CancelAsync(scope, plan, Actor, command.Reason, token), ct);
    }

    [HttpPost("resolutions")]
    public Task<IActionResult> Resolve(long id, ResolutionCommand command, CancellationToken ct)
    {
        command = command with { Reason = command.Reason.Trim(), Action = command.Action.Trim() };
        return WithPlan(id, "resolve-plan", command, (scope, plan, token) =>
            OrderLifecycle.ResolveAsync(scope, plan, Actor, command, token), ct);
    }

    private Task<IActionResult> WithPlan(long id, string operation, object command,
        Func<SalesScope, SalesPlan, CancellationToken, Task<SalesResult>> execute, CancellationToken ct)
    {
        SalesPlan? assignedPlan = null;
        return Command(operation, id, command,
            async (scope, token) => { assignedPlan = await PlanAccess.CoordinatorPlan(scope, id, Actor, token); },
            (scope, token) =>
            {
                var plan = assignedPlan!;
                SalesHttp.RequireVersion(Request, plan.Version);
                return execute(scope, plan, token);
            }, ct);
    }
}

[ApiController]
[Authorize(Roles = ParticipantRoles.Buyer + "," + ParticipantRoles.Coordinator)]
[Route("api/v1/orders")]
public sealed class OrdersController(SalesScope scope) : SalesApiController
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? cursor, CancellationToken ct) =>
        Ok(await OrderQueries.ListAsync(scope, Actor, cursor, ct));

    [HttpGet("{id:long:min(1)}")]
    public async Task<IActionResult> Detail(long id, CancellationToken ct) =>
        Ok(await OrderQueries.DetailAsync(scope, Actor, id, ct));

    [HttpGet("{id:long:min(1)}/milestones")]
    public async Task<IActionResult> Milestones(long id, CancellationToken ct) =>
        Ok(await OrderQueries.MilestonesAsync(scope, Actor, id, ct));
}
