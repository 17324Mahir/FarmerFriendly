using HarvestBridge.BLL.DTOs.Sales;
using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.DAL.Model;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HarvestBridge.Controllers;

public sealed record EmptySalesBody;

[ApiController]
[Route("api/v1")]
public sealed class PlanningController(PlanningService planning) : SalesApiController
{
    [HttpPost("requests/{id:long:min(1)}/claim"), Authorize(Policy = ParticipantRoles.Coordinator)]
    public async Task<IActionResult> Claim(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EmptySalesBody? body, CancellationToken ct) =>
        Result(await planning.ClaimAsync(id, Actor, SubmissionHeaders, VersionHeaders, ct));

    [HttpPost("plans"), Authorize(Policy = ParticipantRoles.Coordinator)]
    public async Task<IActionResult> Create(PlanInput body, CancellationToken ct) =>
        Result(await planning.CreateAsync(body, Actor, SubmissionHeaders, ct));

    [HttpPatch("plans/{id:long:min(1)}"), Authorize(Policy = ParticipantRoles.Coordinator)]
    public async Task<IActionResult> Edit(long id, PlanInput body, CancellationToken ct) =>
        Result(await planning.EditAsync(id, body, Actor, SubmissionHeaders, VersionHeaders, ct));

    [HttpPost("plans/{id:long:min(1)}/quote-rounds"), Authorize(Policy = ParticipantRoles.Coordinator)]
    public async Task<IActionResult> Issue(long id, QuoteRoundInput body, CancellationToken ct) =>
        Result(await planning.IssueAsync(id, body, Actor, SubmissionHeaders, VersionHeaders, ct));

    [HttpGet("plans"), Authorize(Policy = ParticipantRoles.Coordinator)]
    public async Task<IActionResult> ListPlans([FromQuery] string? cursor, CancellationToken ct) =>
        Ok(await planning.ListPlansAsync(Actor, cursor, ct));

    [HttpGet("plans/{id:long:min(1)}"), Authorize(Policy = ParticipantRoles.Coordinator)]
    public async Task<IActionResult> Plan(long id, CancellationToken ct) =>
        Result(await planning.ReadPlanAsync(id, Actor, ct));

    [HttpGet("requests/{id:long:min(1)}/quotes"), Authorize(Roles = "Buyer,Coordinator")]
    public async Task<IActionResult> History(long id, [FromQuery] string? cursor, CancellationToken ct) =>
        Ok(await planning.HistoryAsync(id, Actor, cursor, ct));

    [HttpGet("quote-versions/{id:long:min(1)}"), Authorize(Roles = "Buyer,Coordinator")]
    public async Task<IActionResult> Quote(long id, CancellationToken ct) =>
        Ok(await planning.ReadQuoteAsync(id, Actor, ct));

    [HttpPost("quote-versions/{id:long:min(1)}/accept"), Authorize(Policy = ParticipantRoles.Buyer)]
    public async Task<IActionResult> Accept(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EmptySalesBody? body, CancellationToken ct) =>
        Result(await planning.AcceptAsync(id, null, Actor, SubmissionHeaders, ct));

    [HttpPost("requests/{requestId:long:min(1)}/quote-versions/{id:long:min(1)}/accept"), Authorize(Policy = ParticipantRoles.Buyer)]
    public async Task<IActionResult> AcceptLinked(long requestId, long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EmptySalesBody? body, CancellationToken ct) =>
        Result(await planning.AcceptAsync(id, requestId, Actor, SubmissionHeaders, ct));
}
