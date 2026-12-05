using HarvestBridge.Api.Platform.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Modules.Sales.Planning;

internal static class PlanCommands
{
    internal static async Task AuthorizeClaim(SalesScope scope, long id, CurrentActor actor, CancellationToken ct)
    {
        var request = await PlanAccess.Request(scope, id, actor, ct);
        if (request.AssignedCoordinatorId is int owner && owner != actor.UserId) throw PlanAccess.Forbidden();
    }

    internal static async Task<SalesResult> Claim(SalesScope scope, long id, CurrentActor actor, HttpRequest http, CancellationToken ct)
    {
        var request = await PlanAccess.Request(scope, id, actor, ct);
        SalesHttp.RequireVersion(http, request.Version);
        if (request.AssignedCoordinatorId.HasValue || request.Status != "Open")
            throw PlanAccess.Conflict("Only an unassigned open request can be claimed.");
        var updated = await scope.Port<ISalesMarketplace>().ClaimAsync(scope, id, actor.CooperativeId,
            actor.UserId, request.Version, ct);
        return new SalesResult(200, new { requestId = updated.Id, updated.Revision, coordinatorId = updated.AssignedCoordinatorId }, updated.Version);
    }

    internal static async Task AuthorizeDraft(SalesScope scope, PlanInput input, CurrentActor actor, CancellationToken ct)
    {
        foreach (var requestId in input.RequestIds)
        {
            var request = await PlanAccess.Request(scope, requestId, actor, ct);
            if (request.AssignedCoordinatorId != actor.UserId) throw PlanAccess.Forbidden();
        }
        await PlanAccess.Trip(scope, input.TripId, actor, ct);
    }

    internal static async Task<SalesResult> Draft(SalesScope scope, PlanInput input, CurrentActor actor,
        long? id, HttpRequest http, CancellationToken ct)
    {
        SalesPlan plan;
        if (id.HasValue)
        {
            plan = await PlanAccess.CoordinatorPlan(scope, id.Value, actor, ct);
            SalesHttp.RequireVersion(http, plan.Version);
            if (plan.State is not ("Draft" or "Quoted")) throw PlanAccess.Conflict("This plan cannot be edited.");
            await scope.Db.Entry(plan).Collection(p => p.Requests).LoadAsync(ct);
        }
        else
        {
            plan = new SalesPlan { CooperativeId = actor.CooperativeId, CoordinatorId = actor.UserId, CreatedAtUtc = DateTime.UtcNow };
            scope.Db.Add(plan);
        }

        var requests = new List<RequestFacts>();
        foreach (var requestId in input.RequestIds)
            requests.Add(await PlanAccess.Request(scope, requestId, actor, ct));
        var trip = await PlanAccess.Trip(scope, input.TripId, actor, ct);
        foreach (var request in requests) PlanAccess.RequireOpen(request, actor, trip);

        var occupied = await scope.Db.Set<PlanRequest>().AnyAsync(m => m.IsActive &&
            m.PlanId != plan.Id && input.RequestIds.Contains(m.RequestId), ct);
        if (occupied) throw PlanAccess.Conflict("A request is already active on a different plan.");
        var requestedIds = input.RequestIds.ToHashSet();
        foreach (var existing in plan.Requests) existing.IsActive = requestedIds.Remove(existing.RequestId);
        foreach (var requestId in requestedIds.Order())
            plan.Requests.Add(new PlanRequest { RequestId = requestId });
        plan.TripId = trip.Id;
        plan.State = "Draft";
        if (id.HasValue) scope.TouchPlan(plan);
        await scope.Db.SaveChangesAsync(ct);
        scope.Db.Add(new PlanEvent { PlanId = plan.Id, ActorId = actor.UserId, Kind = id.HasValue ? "PlanEdited" : "PlanCreated", AtUtc = DateTime.UtcNow });
        return new SalesResult(id.HasValue ? 200 : 201, new { planId = plan.Id, plan.Round, plan.State }, plan.Version);
    }
}
