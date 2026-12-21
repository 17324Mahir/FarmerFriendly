using HarvestBridge.BLL.DTOs.Sales;
using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Sales.Orders;

public sealed class OrdersService(SalesScope reads, ICommandRunner commands)
{
    public Task<OrdersPageResponse> ListAsync(CurrentActor actor, string? cursor, CancellationToken ct) =>
        OrderQueries.ListAsync(reads, actor, cursor, ct);

    public Task<OrderDetailsResponse> DetailAsync(CurrentActor actor, long id, CancellationToken ct) =>
        OrderQueries.DetailAsync(reads, actor, id, ct);

    public Task<OrderMilestonesResponse> MilestonesAsync(CurrentActor actor, long id, CancellationToken ct) =>
        OrderQueries.MilestonesAsync(reads, actor, id, ct);

    public Task<CommandResponse> ConfirmAsync(long id, ConfirmCommand command, CurrentActor actor,
        IReadOnlyList<string?> submission, IReadOnlyList<string?> version, CancellationToken ct) =>
        WithPlanAsync(id, "confirm-plan", command, actor, submission, version,
            (scope, plan, token) => Confirmation.ConfirmAsync(scope, plan, command.Round, actor, token), ct);

    public Task<CommandResponse> CancelAsync(long id, CancelCommand command, CurrentActor actor,
        IReadOnlyList<string?> submission, IReadOnlyList<string?> version, CancellationToken ct)
    {
        command = command with { Reason = command.Reason.Trim() };
        return WithPlanAsync(id, "cancel-plan", command, actor, submission, version,
            (scope, plan, token) => OrderLifecycle.CancelAsync(scope, plan, actor, command.Reason, token), ct);
    }

    public Task<CommandResponse> ResolveAsync(long id, ResolutionCommand command, CurrentActor actor,
        IReadOnlyList<string?> submission, IReadOnlyList<string?> version, CancellationToken ct)
    {
        command = command with { Reason = command.Reason.Trim(), Action = command.Action.Trim() };
        return WithPlanAsync(id, "resolve-plan", command, actor, submission, version,
            (scope, plan, token) => OrderLifecycle.ResolveAsync(scope, plan, actor, command, token), ct);
    }

    private Task<CommandResponse> WithPlanAsync(long id, string operation, object command, CurrentActor actor,
        IReadOnlyList<string?> submission, IReadOnlyList<string?> version,
        Func<SalesScope, SalesPlan, CancellationToken, Task<SalesResult>> execute, CancellationToken ct)
    {
        SalesPlan? assignedPlan = null;
        return commands.RunSalesAsync(actor, operation, id, SalesHttp.ParseSubmissionKey(submission), command,
            async (scope, token) => { assignedPlan = await PlanAccess.CoordinatorPlan(scope, id, actor, token); },
            (scope, token) =>
            {
                var plan = assignedPlan!;
                SalesHttp.RequireVersion(version, plan.Version);
                return execute(scope, plan, token);
            }, ct);
    }
}
