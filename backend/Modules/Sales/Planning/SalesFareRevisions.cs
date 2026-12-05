using HarvestBridge.Api.Platform.Identity;

namespace HarvestBridge.Api.Modules.Sales.Planning;

// Logistics calls this within its fare-approval transaction before locking the trip.
// The logistics adapter must verify provider membership before committing the new fare.
public static class SalesFareRevisions
{
    public static async Task InvalidateRoundAsync(SalesScope scope, long planId, long tripId,
        CurrentActor approvingOperator, CancellationToken ct)
    {
        var plan = await scope.LockPlan(planId, ct);
        if (approvingOperator.Role != ParticipantRoles.TransportOperator ||
            approvingOperator.CooperativeId != plan.CooperativeId)
            throw PlanAccess.Forbidden();
        if (plan.TripId != tripId || plan.State is not ("Draft" or "Quoted"))
            throw PlanAccess.Conflict("This plan and trip cannot receive a revised fare.");
        if (plan.State == "Draft") return;
        plan.State = "Draft";
        scope.Db.Add(new PlanEvent
        {
            PlanId = planId, ActorId = approvingOperator.UserId, Kind = "FareRevised",
            AtUtc = DateTime.UtcNow, Reason = "The approved fare changed. A new quote round is required."
        });
    }
}
