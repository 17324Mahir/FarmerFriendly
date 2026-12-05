using HarvestBridge.Api.Platform.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Modules.Sales.Planning;

[ApiController]
[Route("api/v1")]
public sealed class PlanningController(SalesScope reads, IAuthorizationService authorization) : SalesApiController
{
    [HttpPost("requests/{id:long:min(1)}/claim"), Authorize(Policy = ParticipantRoles.Coordinator)]
    public Task<IActionResult> Claim(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EmptySalesBody? body, CancellationToken ct) =>
        Command("request.claim", id, new { }, (s, t) => PlanCommands.AuthorizeClaim(s, id, Actor, t),
            (s, t) => PlanCommands.Claim(s, id, Actor, Request, t), ct);

    [HttpPost("plans"), Authorize(Policy = ParticipantRoles.Coordinator)]
    public Task<IActionResult> Create(PlanInput body, CancellationToken ct)
    {
        var draft = body.Normalize();
        return Command("plan.create", null, draft, (s, t) => PlanCommands.AuthorizeDraft(s, draft, Actor, t),
            (s, t) => PlanCommands.Draft(s, draft, Actor, null, Request, t), ct);
    }

    [HttpPatch("plans/{id:long:min(1)}"), Authorize(Policy = ParticipantRoles.Coordinator)]
    public Task<IActionResult> Edit(long id, PlanInput body, CancellationToken ct)
    {
        var draft = body.Normalize();
        return Command("plan.edit", id, draft, (s, t) => PlanAccess.CoordinatorPlan(s, id, Actor, t),
            (s, t) => PlanCommands.Draft(s, draft, Actor, id, Request, t), ct, requireKey: false);
    }

    [HttpPost("plans/{id:long:min(1)}/quote-rounds"), Authorize(Policy = ParticipantRoles.Coordinator)]
    public Task<IActionResult> Issue(long id, QuoteRoundInput body, CancellationToken ct)
    {
        var round = body.Normalize();
        return Command("plan.quote", id, round, (s, t) => PlanAccess.CoordinatorPlan(s, id, Actor, t),
            (s, t) => QuoteIssuer.Issue(s, id, round, Actor, Request, t), ct);
    }

    [HttpGet("plans"), Authorize(Policy = ParticipantRoles.Coordinator)]
    public async Task<IActionResult> ListPlans([FromQuery] string? cursor, CancellationToken ct)
    {
        var after = SalesHttp.ParseCursor(cursor);
        var actor = Actor;
        var data = await reads.Db.Set<SalesPlan>().AsNoTracking()
            .Where(p => p.CooperativeId == actor.CooperativeId && p.CoordinatorId == actor.UserId && p.Id > after)
            .OrderBy(p => p.Id).Take(51).Select(p => new { planId = p.Id, p.TripId, p.Round, p.State, p.Version }).ToListAsync(ct);
        return Ok(new { items = data.Take(50).Select(p => new { p.planId, p.TripId, p.Round, p.State, etag = SalesHttp.Tag(p.Version) }),
            nextCursor = data.Count > 50 ? SalesHttp.MakeCursor(data[49].planId) : null });
    }

    [HttpGet("plans/{id:long:min(1)}"), Authorize(Policy = ParticipantRoles.Coordinator)]
    public async Task<IActionResult> Plan(long id, CancellationToken ct)
    {
        var plan = await reads.Db.Set<SalesPlan>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw PlanAccess.Missing();
        var resource = ParticipantResource.Coordinator(plan.CooperativeId, plan.CoordinatorId);
        if (!(await authorization.AuthorizeAsync(User, resource, ParticipantResourcePolicy.Name)).Succeeded)
            throw PlanAccess.Forbidden();
        var requests = await reads.Db.Set<PlanRequest>().AsNoTracking().Where(m => m.PlanId == id && m.IsActive)
            .OrderBy(m => m.RequestId).Select(m => new { m.RequestId,
                quoteVersionId = m.Quotes.Where(q => q.Round == plan.Round && plan.State != "Draft").Select(q => (long?)q.Id).FirstOrDefault(),
                accepted = plan.State != "Draft" && m.Quotes.Any(q => q.Round == plan.Round && q.Acceptance != null) })
            .ToArrayAsync(ct);
        Response.Headers.ETag = SalesHttp.Tag(plan.Version);
        return Ok(new { planId = id, plan.TripId, plan.Round, plan.State, requests });
    }

    [HttpGet("requests/{id:long:min(1)}/quotes"), Authorize(Roles = "Buyer,Coordinator")]
    public async Task<IActionResult> History(long id, [FromQuery] string? cursor, CancellationToken ct)
    {
        var actor = Actor;
        var request = await PlanAccess.Request(reads, id, actor, ct);
        QuoteAccess.AuthorizeRequest(request, actor);
        var after = SalesHttp.ParseCursor(cursor);
        var rows = await reads.Db.Set<QuoteVersion>().AsNoTracking().AsSplitQuery()
            .Include(q => q.PlanRequest).Include(q => q.Acceptance).Include(q => q.Lines).ThenInclude(l => l.StorageDays)
            .Where(q => q.Id > after && q.PlanRequest.RequestId == id && q.PlanRequest.Plan.CooperativeId == actor.CooperativeId &&
                (actor.Role == ParticipantRoles.Buyer ? q.BuyerId == actor.UserId : q.PlanRequest.Plan.CoordinatorId == actor.UserId))
            .OrderBy(q => q.Id).Take(51).ToArrayAsync(ct);
        return Ok(new { items = rows.Take(50).Select(QuoteAccess.View), nextCursor = rows.Length > 50 ? SalesHttp.MakeCursor(rows[49].Id) : null });
    }

    [HttpGet("quote-versions/{id:long:min(1)}"), Authorize(Roles = "Buyer,Coordinator")]
    public async Task<IActionResult> Quote(long id, CancellationToken ct)
    {
        var (quote, _) = await QuoteAccess.Load(reads, id, null, Actor, false, ct);
        await reads.Db.Entry(quote).Collection(q => q.Lines).Query().Include(l => l.StorageDays).LoadAsync(ct);
        return Ok(QuoteAccess.View(quote));
    }

    [HttpPost("quote-versions/{id:long:min(1)}/accept"), Authorize(Policy = ParticipantRoles.Buyer)]
    public Task<IActionResult> Accept(long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EmptySalesBody? body, CancellationToken ct) => AcceptVersion(id, null, ct);

    [HttpPost("requests/{requestId:long:min(1)}/quote-versions/{id:long:min(1)}/accept"), Authorize(Policy = ParticipantRoles.Buyer)]
    public Task<IActionResult> AcceptLinked(long requestId, long id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] EmptySalesBody? body, CancellationToken ct) => AcceptVersion(id, requestId, ct);

    private Task<IActionResult> AcceptVersion(long id, long? requestId, CancellationToken ct) =>
        Command("quote.accept", id, new { }, (s, t) => QuoteAccess.Load(s, id, requestId, Actor, true, t),
            (s, t) => QuoteAccess.Accept(s, id, requestId, Actor, t), ct);
}
