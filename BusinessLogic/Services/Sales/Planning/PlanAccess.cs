using HarvestBridge.BLL.Services.Identity;
using HarvestBridge.DAL.Model;

namespace HarvestBridge.BLL.Services.Sales.Planning;

internal static class PlanAccess
{
    internal static SalesError Forbidden() => new(403, "forbidden", "Access denied.");
    internal static SalesError Missing() => new(404, "not_found", "Resource not found.");
    internal static SalesError Conflict(string message) => new(409, "plan_conflict", message);
    internal static SalesError Superseded() => new(409, "quote_superseded", "Refresh the plan and issue a current quote.");

    internal static async Task<RequestFacts> Request(SalesScope scope, long id, CurrentActor actor, CancellationToken ct)
    {
        var request = await scope.Port<ISalesMarketplace>().RequestAsync(scope, id, ct) ?? throw Missing();
        if (request.CooperativeId != actor.CooperativeId) throw Forbidden();
        return request;
    }

    internal static async Task<TripFacts> Trip(SalesScope scope, long id, CurrentActor actor, CancellationToken ct)
    {
        var trip = await scope.Port<ISalesLogistics>().TripAsync(scope, id, ct) ?? throw Missing();
        if (!ParticipantResource.Coordinator(trip.CooperativeId, trip.CoordinatorId).Allows(actor)) throw Forbidden();
        return trip;
    }

    internal static async Task<SalesPlan> CoordinatorPlan(SalesScope scope, long id, CurrentActor actor, CancellationToken ct)
    {
        var plan = await scope.LockPlan(id, ct);
        if (!ParticipantResource.Coordinator(plan.CooperativeId, plan.CoordinatorId).Allows(actor)) throw Forbidden();
        return plan;
    }

    internal static void RequireOpen(RequestFacts request, CurrentActor actor, TripFacts trip)
    {
        if (request.AssignedCoordinatorId != actor.UserId) throw Forbidden();
        if (request.Status != "Open" || trip.Status != "Open")
            throw Conflict("An open request and an open trip are required.");
        if (!string.Equals(request.Destination.Trim(), trip.Destination.Trim(), StringComparison.OrdinalIgnoreCase) ||
            request.DeliveryStartUtc >= trip.DeliverToUtc || trip.DeliverFromUtc >= request.DeliveryEndUtc)
            throw Conflict("The trip must serve the request's destination and delivery window.");
    }
}
