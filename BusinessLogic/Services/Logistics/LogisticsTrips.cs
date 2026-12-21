using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.BLL.Services.Tracking;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed partial class LogisticsCapacityService
{
    public async Task<object> TripsAsync(
        TripQueryDto query, CurrentActor actor, CancellationToken ct)
    {
        await LogisticsAccess.ActiveAsync(data, actor, ct,
            ParticipantRoles.Coordinator,
            ParticipantRoles.TransportOperator);

        var after = MarketplaceHttp.ParseIdCursor(query.Cursor);
        var from = MarketplaceHttp.ParseUtcFilter(
            query.DeliverFromUtc, "delivery start");
        var until = MarketplaceHttp.ParseUtcFilter(
            query.DeliverToUtc, "delivery end");

        if (from.HasValue && until.HasValue && from >= until)
            throw CapacityRules.Invalid(
                "Use an increasing delivery search window.");

        if (query.GrossG is <= 0 || query.Crates is <= 0)
            throw CapacityRules.Invalid(
                "Search quantities must be positive.");

        var destination = MarketplaceHttp.OptionalText(
            query.Destination, 240, "Destination");

        var rows = await data.SearchTripsAsync(
            new TripSearch(
                Providers(actor, "Transport"),
                after,
                PageSize + 1,
                actor.Role == ParticipantRoles.Coordinator ? actor.UserId : null,
                destination,
                from,
                until,
                query.GrossG,
                query.Crates),
            ct);

        var memberships = await data.ListBookedPlansAsync(
            rows.Select(t => t.Id).ToArray(), ct);

        return Page(
            rows.Select(t => TripView(
                t,
                memberships
                    .Where(m => m.TripId == t.Id)
                    .Select(m => m.PlanId)
                    .Order()
                    .ToArray()))
            .ToList(),
            t => t.TripId);
    }

    public async Task<CommandResponse> TripAsync(
        long id, CurrentActor actor, CancellationToken ct)
    {
        var trip = await LogisticsAccess.TripAsync(data, id, actor, true, ct);

        var plans = await data.ListTripPlanIdsAsync(id, activeOnly: true, ct);

        return new CommandResponse(
            200, TripView(trip, plans), trip.Version);
    }

    public Task<CommandResponse> CreateTripAsync(
        TripInput input,
        CurrentActor actor,
        IReadOnlyList<string?> keys,
        CancellationToken ct)
    {
        var value = CapacityRules.Normalize(input);
        var key = MarketplaceHttp.ParseSubmissionKey(keys);

        return commands.RunAsync(
            actor, "logistics.trip.create", null, key, value,

            async (scope, token) =>
            {
                var vehicle = await Repo(scope).FindVehicleAsync(value.VehicleId, token)
                    ?? throw CapacityRules.Missing("Vehicle not found.");

                await LogisticsAccess.ProviderAsync(Repo(scope), vehicle.ProviderId,
                    actor, "Transport", token);
            },

            async (scope, token) =>
            {
                var vehicle = await Repo(scope).FindVehicleAsync(value.VehicleId, token)
                    ?? throw CapacityRules.Missing("Vehicle not found.");

                var provider = await LogisticsAccess.ProviderAsync(Repo(scope), vehicle.ProviderId,
                    actor, "Transport", token);

                if (value.MaxGrossG > vehicle.RatedGrossG ||
                    value.MaxCrates > vehicle.RatedCrates)
                {
                    throw CapacityRules.Invalid(
                        "Trip capacity cannot exceed the vehicle's rated limits.");
                }

                await LogisticsAccess.DriverAsync(Repo(scope), value.DriverId, provider, token);

                var coordinator = await assignment.ResolveAsync(
                    Repo(scope), provider, token);

                var trip = new Trip
                {
                    VehicleId = value.VehicleId,
                    CoordinatorId = coordinator,
                    DriverId = value.DriverId,
                    DriverAssignmentRevision = 1,
                    Destination = value.Destination,
                    PickupFromUtc = value.PickupFromUtc,
                    PickupToUtc = value.PickupToUtc,
                    DeliverFromUtc = value.DeliverFromUtc,
                    DeliverToUtc = value.DeliverToUtc,
                    MaxGrossG = value.MaxGrossG,
                    MaxCrates = value.MaxCrates,
                    FareBudgetBdt = value.FareBudgetBdt,
                    Status = "Open"
                };

                Repo(scope).Add(trip);
                await Repo(scope).SaveChangesAsync(token);

                return new CommandResponse(
                    201, TripView(trip), trip.Version);
            },
            ct);
    }

    public Task<CommandResponse> EditTripAsync(
        long id,
        TripInput input,
        CurrentActor actor,
        IReadOnlyList<string?> keys,
        IReadOnlyList<string?> tags,
        CancellationToken ct)
    {
        var value = CapacityRules.Normalize(input);
        var key = MarketplaceHttp.ParseSubmissionKey(keys, false);

        return commands.RunAsync(
            actor, "logistics.trip.edit", id, key, value,

            async (scope, token) =>
            {
                await Repo(scope).LockTripAsync(id, token);

                await LogisticsAccess.TripAsync(Repo(scope), id, actor, false, token);
            },

            async (scope, token) =>
            {
                var trip = await Repo(scope).LockTripAsync(id, token)
                    ?? throw CapacityRules.Missing("Trip not found.");

                MarketplaceHttp.RequireVersion(tags, trip.Version);

                if (trip.Status is not ("Open" or "Dispatched"))
                    throw CapacityRules.Conflict("This trip is closed.");

                var currentProvider = await Repo(scope).GetVehicleProviderAsync(trip.VehicleId, token);

                var vehicle = await Repo(scope).FindVehicleAsync(value.VehicleId, token)
                    ?? throw CapacityRules.Missing("Vehicle not found.");

                if (vehicle.ProviderId != currentProvider.Id)
                    throw CapacityRules.Invalid(
                        "A trip must stay with its original transport provider.");

                var provider = await LogisticsAccess.ProviderAsync(Repo(scope), vehicle.ProviderId,
                    actor, "Transport", token);

                await LogisticsAccess.DriverAsync(Repo(scope), value.DriverId, provider, token);

                if (value.MaxGrossG > vehicle.RatedGrossG ||
                    value.MaxCrates > vehicle.RatedCrates)
                {
                    throw CapacityRules.Invalid(
                        "Trip capacity cannot exceed the vehicle's rated limits.");
                }

                if (value.MaxGrossG < trip.UsedGrossG ||
                    value.MaxCrates < trip.UsedCrates ||
                    value.FareBudgetBdt < trip.CommittedFareBdt)
                {
                    throw CapacityRules.Conflict(
                        "Published limits cannot be lower than already booked capacity or fare.",
                        "trip_capacity");
                }

                var routeChanged =
                    trip.VehicleId != value.VehicleId ||
                    trip.Destination != value.Destination ||
                    trip.PickupFromUtc != value.PickupFromUtc ||
                    trip.PickupToUtc != value.PickupToUtc ||
                    trip.DeliverFromUtc != value.DeliverFromUtc ||
                    trip.DeliverToUtc != value.DeliverToUtc;

                var booked = await Repo(scope).HasActiveTripReservationsAsync(id, token);

                if (booked && routeChanged)
                    throw CapacityRules.Conflict(
                        "Booked trips retain their accepted vehicle, route and windows.",
                        "booked_trip");

                if (trip.Status == "Dispatched" &&
                    (routeChanged ||
                     trip.MaxGrossG != value.MaxGrossG ||
                     trip.MaxCrates != value.MaxCrates ||
                     trip.FareBudgetBdt != value.FareBudgetBdt))
                {
                    throw CapacityRules.Conflict(
                        "Only driver reassignment is available after dispatch.");
                }

                if (trip.DriverId != value.DriverId)
                {
                    if (trip.DriverAssignmentRevision == int.MaxValue)
                        throw CapacityRules.Conflict(
                            "This assignment cannot be revised further.");

                    await TrackingLifecycle.CloseAsync(
                        scope.Db, id, "DriverReassigned",
                        CapacityRules.Now(clock), token);

                    trip.DriverAssignmentRevision++;
                    trip.DriverId = value.DriverId;
                }

                trip.VehicleId = value.VehicleId;
                trip.Destination = value.Destination;
                trip.PickupFromUtc = value.PickupFromUtc;
                trip.PickupToUtc = value.PickupToUtc;
                trip.DeliverFromUtc = value.DeliverFromUtc;
                trip.DeliverToUtc = value.DeliverToUtc;
                trip.MaxGrossG = value.MaxGrossG;
                trip.MaxCrates = value.MaxCrates;
                trip.FareBudgetBdt = value.FareBudgetBdt;

                await Repo(scope).SaveChangesAsync(token);

                return new CommandResponse(
                    200, TripView(trip), trip.Version);
            },
            ct);
    }

    public async Task<object> FareRequestsAsync(
        long id,
        CurrentActor actor,
        string? cursor,
        CancellationToken ct)
    {
        var trip = await LogisticsAccess.TripAsync(data, id, actor, false, ct);

        var after = MarketplaceHttp.ParseIdCursor(cursor);

        var plans = await data.ListPlansAwaitingFareAsync(id, after, PageSize + 1, ct);
        var ids = plans.Select(p => p.Id).ToArray();
        var offers = await data.ListFareOffersAsync(id, ids, ct);
        var requests = await data.ListPlanDemandAsync(ids, ct);
        var quoted = await data.ListQuotedLoadsAsync(ids, ct);

        try
        {
            var result = plans.Select(p =>
            {
                var latest = offers.FirstOrDefault(
                    f => f.PlanId == p.Id);

                var demand = requests
                    .Where(r => r.PlanId == p.Id)
                    .ToArray();

                var load = quoted
                    .Where(q => q.PlanId == p.Id)
                    .ToArray();

                return new FareRequestView(
                    p.Id,
                    p.State,
                    p.Round,
                    latest?.Revision ?? 0,
                    latest?.Id,
                    latest?.AmountBdt,
                    trip.Destination,
                    trip.PickupFromUtc,
                    trip.PickupToUtc,
                    demand.Length == 0
                        ? null
                        : demand.Max(r => r.DeliveryStartUtc),
                    demand.Length == 0
                        ? null
                        : demand.Min(r => r.DeliveryEndUtc),
                    demand.Sum(r => r.RequestedG),
                    p.State == "Quoted"
                        ? load.Sum(q => q.GrossG)
                        : null,
                    p.State == "Quoted"
                        ? load.Sum(q => q.Crates)
                        : null);
            }).ToList();

            return Page(result, p => p.PlanId);
        }
        catch (OverflowException)
        {
            throw CapacityRules.Conflict(
                "The combined plan load exceeds the supported quantity range.",
                "load_overflow");
        }
    }

    public Task<CommandResponse> ApproveFareAsync(
        long id,
        FareOfferInput input,
        CurrentActor actor,
        IReadOnlyList<string?> keys,
        CancellationToken ct)
    {
        MarketplaceHttp.Positive(input.PlanId, "plan ID");
        CapacityRules.Money(input.AmountBdt);

        if (input.ExpectedRevision < 0 ||
            input.ExpectedRevision == int.MaxValue)
        {
            throw CapacityRules.Invalid(
                "Supply a valid previous fare revision.");
        }

        var key = MarketplaceHttp.ParseSubmissionKey(keys);

        return commands.RunAsync(
            actor, "logistics.fare.approve", id, key, input,

            async (scope, token) =>
            {
                var plan = await Sales(scope).LockPlan(
                    input.PlanId, token);

                if (plan.TripId != id ||
                    plan.CooperativeId != actor.CooperativeId)
                {
                    throw CapacityRules.Missing(
                        "Plan not found on this trip.");
                }

                await LogisticsAccess.TripAsync(Repo(scope), id, actor, false, token);
            },

            async (scope, token) =>
            {
                var sales = Sales(scope);

                // Sales locks the plan and invalidates an earlier
                // quotation before Logistics locks the trip.
                await SalesFareRevisions.InvalidateRoundAsync(
                    sales, input.PlanId, id, actor, token);

                var trip = await Repo(scope).LockTripAsync(id, token)
                    ?? throw CapacityRules.Missing("Trip not found.");

                if (trip.Status != "Open")
                    throw CapacityRules.Conflict(
                        "Only an open trip can approve fares.");

                var plan = await Repo(scope).FindPlanAsync(input.PlanId, token)
                    ?? throw CapacityRules.Missing("Plan not found on this trip.");

                if (plan.CoordinatorId != trip.CoordinatorId)
                    throw CapacityRules.Conflict(
                        "The plan belongs to another coordinator.");

                var revision = await Repo(scope).LatestFareRevisionAsync(input.PlanId, token);

                if (revision != input.ExpectedRevision)
                    throw CapacityRules.Conflict(
                        "The fare has a newer revision. Refresh before approving.",
                        "fare_revision");

                if (input.AmountBdt >
                    trip.FareBudgetBdt - trip.CommittedFareBdt)
                {
                    throw CapacityRules.Conflict(
                        "This fare portion exceeds the uncommitted trip budget.",
                        "fare_budget");
                }

                var offer = new FareOffer
                {
                    TripId = id,
                    PlanId = input.PlanId,
                    Revision = revision + 1,
                    AmountBdt = input.AmountBdt,
                    ApprovedBy = actor.UserId,
                    ApprovedAtUtc = CapacityRules.Now(clock)
                };

                Repo(scope).Add(offer);
                sales.TouchPlan(plan);
                await Repo(scope).SaveChangesAsync(token);

                return new CommandResponse(
                    201,
                    new
                    {
                        FareOfferId = offer.Id,
                        offer.TripId,
                        offer.PlanId,
                        offer.Revision,
                        offer.AmountBdt,
                        offer.ApprovedAtUtc
                    });
            },
            ct);
    }
}
