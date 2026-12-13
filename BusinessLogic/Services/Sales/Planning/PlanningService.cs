using HarvestBridge.BLL.DTOs.Sales;
using HarvestBridge.BLL.Services.Identity;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Sales.Planning;

public sealed class PlanningService(SalesScope reads, ICommandRunner commands)
{
    private const int PageSize = 50;

    public Task<CommandResponse> ClaimAsync(long id, CurrentActor actor, IReadOnlyList<string?> submission,
        IReadOnlyList<string?> version, CancellationToken ct) =>
        commands.RunSalesAsync(actor, "request.claim", id, SalesHttp.ParseSubmissionKey(submission), new { },
            (scope, token) => PlanCommands.AuthorizeClaim(scope, id, actor, token),
            (scope, token) => PlanCommands.Claim(scope, id, actor, version, token), ct);

    public Task<CommandResponse> CreateAsync(PlanInput input, CurrentActor actor, IReadOnlyList<string?> submission,
        CancellationToken ct)
    {
        var draft = input.Normalize();
        return commands.RunSalesAsync(actor, "plan.create", null, SalesHttp.ParseSubmissionKey(submission), draft,
            (scope, token) => PlanCommands.AuthorizeDraft(scope, draft, actor, token),
            (scope, token) => PlanCommands.Draft(scope, draft, actor, null, [], token), ct);
    }

    public Task<CommandResponse> EditAsync(long id, PlanInput input, CurrentActor actor,
        IReadOnlyList<string?> submission, IReadOnlyList<string?> version, CancellationToken ct)
    {
        var draft = input.Normalize();
        return commands.RunSalesAsync(actor, "plan.edit", id, SalesHttp.ParseSubmissionKey(submission, required: false), draft,
            (scope, token) => PlanAccess.CoordinatorPlan(scope, id, actor, token),
            (scope, token) => PlanCommands.Draft(scope, draft, actor, id, version, token), ct);
    }

    public Task<CommandResponse> IssueAsync(long id, QuoteRoundInput input, CurrentActor actor,
        IReadOnlyList<string?> submission, IReadOnlyList<string?> version, CancellationToken ct)
    {
        var round = input.Normalize();
        return commands.RunSalesAsync(actor, "plan.quote", id, SalesHttp.ParseSubmissionKey(submission), round,
            (scope, token) => PlanAccess.CoordinatorPlan(scope, id, actor, token),
            (scope, token) => QuoteIssuer.Issue(scope, id, round, actor, version, token), ct);
    }

    public async Task<object> ListPlansAsync(CurrentActor actor, string? cursor, CancellationToken ct)
    {
        var after = SalesHttp.ParseCursor(cursor);
        var data = await reads.Repository.ListPlansAsync(actor, after, PageSize + 1, ct);
        return new
        {
            items = data.Take(PageSize).Select(p => new { p.PlanId, p.TripId, p.Round, p.State, etag = SalesHttp.Tag(p.Version) }),
            nextCursor = data.Count > PageSize ? SalesHttp.MakeCursor(data[PageSize - 1].PlanId) : null
        };
    }

    public async Task<SalesResult> ReadPlanAsync(long id, CurrentActor actor, CancellationToken ct)
    {
        var plan = await reads.Repository.ReadPlanAsync(id, ct) ?? throw PlanAccess.Missing();
        if (!ParticipantResource.Coordinator(plan.CooperativeId, plan.CoordinatorId).Allows(actor))
            throw PlanAccess.Forbidden();
        var requests = await reads.Repository.ReadPlanRequestsAsync(plan, ct);
        return new SalesResult(200, new { planId = id, plan.TripId, plan.Round, plan.State, requests }, plan.Version);
    }

    public async Task<object> HistoryAsync(long id, CurrentActor actor, string? cursor, CancellationToken ct)
    {
        var request = await PlanAccess.Request(reads, id, actor, ct);
        QuoteAccess.AuthorizeRequest(request, actor);
        var after = SalesHttp.ParseCursor(cursor);
        var rows = await reads.Repository.QuoteHistoryAsync(id, actor, after, PageSize + 1, ct);
        return new
        {
            items = rows.Take(PageSize).Select(QuoteAccess.View),
            nextCursor = rows.Length > PageSize ? SalesHttp.MakeCursor(rows[PageSize - 1].Id) : null
        };
    }

    public async Task<object> ReadQuoteAsync(long id, CurrentActor actor, CancellationToken ct)
    {
        var (quote, _) = await QuoteAccess.Load(reads, id, null, actor, false, ct);
        await reads.Repository.LoadQuoteLinesAsync(quote, ct);
        return QuoteAccess.View(quote);
    }

    public Task<CommandResponse> AcceptAsync(long id, long? requestId, CurrentActor actor,
        IReadOnlyList<string?> submission, CancellationToken ct) =>
        commands.RunSalesAsync(actor, "quote.accept", id, SalesHttp.ParseSubmissionKey(submission), new { },
            (scope, token) => QuoteAccess.Load(scope, id, requestId, actor, true, token),
            (scope, token) => QuoteAccess.Accept(scope, id, requestId, actor, token), ct);
}
