using HarvestBridge.Api.Platform.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Modules.Sales.Orders;

public static class OrderLifecycle
{
    internal static async Task<SalesResult> CancelAsync(SalesScope scope, SalesPlan plan, CurrentActor actor,
        string reason, CancellationToken ct)
    {
        if (plan.State == "Completed")
            throw new SalesError(409, "already_dispatched", "Use a resolution for a dispatched order.");
        var released = ReleasedResources.None;
        if (plan.State is "Draft" or "Quoted")
        {
            await DeactivateMembers(scope, plan.Id, ct);
            FinalizeCancellation(scope, plan, actor.UserId, reason);
        }
        else if (plan.State is "Confirmed" or "CancelPending")
        {
            if (plan.State == "Confirmed")
                scope.Db.Add(Audit(plan.Id, actor.UserId, "CancellationRequested", reason));
            else
                reason = await CancellationReason(scope, plan.Id, ct);

            released = await ReleaseAsync(scope, plan, actor, reason, ct);
        }
        else if (plan.State != "Cancelled")
        {
            throw new SalesError(409, "invalid_plan_state", "This plan cannot be cancelled in its current state.");
        }
        await scope.Db.SaveChangesAsync(ct);
        return new SalesResult(200, new { PlanId = plan.Id, plan.State,
            Released = new { released.NetG, released.TripGrossG, released.TripCrates, released.FreightBdt,
                released.BayDayGrossG, released.BayDayCrates }, OutstandingCustodyIds = released.OutstandingLineIds }, plan.Version);
    }

    private static async Task<ReleasedResources> ReleaseAsync(SalesScope scope, SalesPlan plan, CurrentActor actor,
        string reason, CancellationToken ct)
    {
        var orders = await scope.Db.Set<SalesOrder>().Where(o => o.PlanId == plan.Id)
            .Include(o => o.Lines).OrderBy(o => o.Id).ToListAsync(ct);
        if (orders.Count == 0)
            throw new InvalidOperationException("A confirmed plan must contain orders.");
        var ids = orders.SelectMany(o => o.Lines).Select(l => l.Id).Order().ToArray();
        var aftercare = scope.Port<IOrderAftercare>();
        var released = await aftercare.ReleaseUnusedAsync(scope, plan.Id, ids, ct);
        if (released.OutstandingLineIds.Except(ids).Any())
            throw new InvalidOperationException("Cancellation evidence referenced an unrelated order line.");
        if (released.OutstandingLineIds.Count == 0)
        {
            foreach (var order in orders)
                await aftercare.RecordCancellationAsync(scope, order.Id, actor, reason, ct);
            await DeactivateMembers(scope, plan.Id, ct);
            FinalizeCancellation(scope, plan, actor.UserId, reason);
        }
        else if (plan.State != "CancelPending")
        {
            plan.State = "CancelPending";
            scope.Db.Add(Audit(plan.Id, actor.UserId, "CancelPending", reason));
        }
        return released;
    }

    private static async Task DeactivateMembers(SalesScope scope, long planId, CancellationToken ct)
    {
        var active = await scope.Db.Set<PlanRequest>().Where(m => m.PlanId == planId && m.IsActive).ToListAsync(ct);
        foreach (var member in active)
            member.IsActive = false;
    }

    private static void FinalizeCancellation(SalesScope scope, SalesPlan plan, int actorId, string reason)
    {
        plan.State = "Cancelled";
        plan.CancelledAtUtc = DateTime.UtcNow;
        scope.Db.Add(Audit(plan.Id, actorId, "Cancelled", reason));
    }

    internal static async Task<SalesResult> ResolveAsync(SalesScope scope, SalesPlan plan, CurrentActor actor,
        ResolutionCommand command, CancellationToken ct)
    {
        if (plan.State is not ("Confirmed" or "CancelPending" or "Completed"))
            throw new SalesError(409, "invalid_plan_state", "This plan has no shipment to resolve.");

        var evidence = command.Evidence;
        var orderId = await (from order in scope.Db.Set<SalesOrder>()
            from line in order.Lines
            where order.PlanId == plan.Id && line.Id == evidence.OrderLineId
            select (long?)order.Id).SingleOrDefaultAsync(ct);
        if (!orderId.HasValue)
            throw new SalesError(400, "invalid_evidence", "Evidence must belong to this plan.");

        var progress = await scope.Port<IOrderAftercare>().ReadProgressAsync(scope, orderId.Value, ct);
        var lineFacts = progress.Milestones.Where(m => m.OrderLineId == evidence.OrderLineId).ToArray();
        if (!IsPhysicalMilestone(evidence.Kind) || !lineFacts.Any(m => m.Kind == evidence.Kind))
            throw new SalesError(409, "evidence_missing", "The referenced physical evidence has not been recorded.");
        if (plan.State != "CancelPending" && !lineFacts.Any(m => m.Kind == "Dispatched"))
            throw new SalesError(409, "resolution_unavailable", "A resolution requires dispatch or pending custody.");

        var entry = Audit(plan.Id, actor.UserId, "Resolution", command.Reason.Trim());
        entry.Action = command.Action.Trim();
        entry.EvidenceOrderLineId = evidence.OrderLineId;
        entry.EvidenceKind = evidence.Kind;
        scope.Db.Add(entry);
        scope.TouchPlan(plan);
        // A note never releases stock or custody. Receipt and custody facts alone permit completion.
        if (plan.State == "Confirmed")
            await CompleteIfReady(scope, plan, actor, ct);
        await scope.Db.SaveChangesAsync(ct);
        return new SalesResult(201, new { PlanId = plan.Id, EventId = entry.Id, plan.State, entry.AtUtc }, plan.Version);
    }

    // Logistics and Settlement call this inside their existing transaction after persisting physical
    // return/release, receipt or dispute facts. They acquire the same plan lock before their mutations.
    public static async Task UpdateFromEvidenceAsync(SalesScope scope, long planId, CurrentActor actor,
        CancellationToken ct)
    {
        if (scope.Db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Shipment finalization requires the caller's open transaction.");
        var plan = await scope.LockPlan(planId, ct);
        if (actor.CooperativeId != plan.CooperativeId)
            throw new SalesError(403, "forbidden", "Access denied.");
        if (plan.State == "Confirmed")
            await CompleteIfReady(scope, plan, actor, ct);
        else if (plan.State == "CancelPending")
            await ReleaseAsync(scope, plan, actor, await CancellationReason(scope, planId, ct), ct);
        await scope.Db.SaveChangesAsync(ct);
    }

    private static async Task CompleteIfReady(SalesScope scope, SalesPlan plan, CurrentActor actor, CancellationToken ct)
    {
        var orders = await scope.Db.Set<SalesOrder>().Where(o => o.PlanId == plan.Id)
            .Include(o => o.Lines).OrderBy(o => o.Id).ToListAsync(ct);
        if (orders.Count == 0)
            return;
        var aftercare = scope.Port<IOrderAftercare>();
        foreach (var order in orders)
        {
            var progress = await aftercare.ReadProgressAsync(scope, order.Id, ct);
            if (!progress.ReceiptIssued || progress.HasOpenIssue || progress.HasOutstandingCustody)
                return;
            var received = progress.Milestones.Where(m => m.Kind == "Received").Select(m => m.OrderLineId).ToHashSet();
            if (order.Lines.Count == 0 || order.Lines.Any(line => !received.Contains(line.Id)))
                return;
        }
        plan.State = "Completed";
        scope.Db.Add(Audit(plan.Id, actor.UserId, "Completed", null));
    }

    internal static bool IsPhysicalMilestone(string kind) =>
        kind is "Collected" or "InStorage" or "StorageReleased" or "Returned" or "Dispatched" or "Received";

    private static async Task<string> CancellationReason(SalesScope scope, long planId, CancellationToken ct) =>
        await scope.Db.Set<PlanEvent>().Where(e => e.PlanId == planId && e.Kind == "CancellationRequested")
            .OrderBy(e => e.Id).Select(e => e.Reason).FirstOrDefaultAsync(ct)
        ?? throw new InvalidOperationException("A pending cancellation must have an initiating reason.");

    private static PlanEvent Audit(long planId, int actorId, string kind, string? reason) =>
        new() { PlanId = planId, ActorId = actorId, Kind = kind, Reason = reason, AtUtc = DateTime.UtcNow };
}
