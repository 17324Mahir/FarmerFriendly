
using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.BLL.Services.Tracking;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed partial class LogisticsCapacityService
{
    public async Task<object> TripsAsync(
        TripQueryDto query, CurrentActor actor, CancellationToken ct)
    {
        await LogisticsAccess.ActiveAsync(
            db, actor, ct,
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

        var providers = ProviderIds(db, actor, "Transport");
        var vehicles = db.Vehicles
            .Where(v => providers.Contains(v.ProviderId))
            .Select(v => v.Id);

        var trips = db.Trips.AsNoTracking()
            .Where(t => vehicles.Contains(t.VehicleId) && t.Id > after);

        if (actor.Role == ParticipantRoles.Coordinator)
            trips = trips.Where(t => t.CoordinatorId == actor.UserId);

        if (destination is not null)
            trips = trips.Where(t => t.Destination == destination);

        if (from.HasValue)
            trips = trips.Where(t => t.DeliverToUtc > from.Value);

        if (until.HasValue)
            trips = trips.Where(t => t.DeliverFromUtc < until.Value);

        if (query.GrossG.HasValue)
            trips = trips.Where(t =>
                t.Status == "Open" &&
                t.MaxGrossG - t.UsedGrossG >= query.GrossG.Value);

        if (query.Crates.HasValue)
            trips = trips.Where(t =>
                t.Status == "Open" &&
                t.MaxCrates - t.UsedCrates >= query.Crates.Value);

        var rows = await trips.OrderBy(t => t.Id)
            .Take(PageSize + 1)
            .ToListAsync(ct);

        var ids = rows.Select(t => t.Id).ToArray();

        var memberships = await (
            from reservation in db.TripReservations
            join line in db.Set<OrderLine>()
                on reservation.OrderLineId equals line.Id
            join order in db.Set<SalesOrder>()
                on line.OrderId equals order.Id
            where ids.Contains(reservation.TripId) &&
                  reservation.State != "Released"
            select new { reservation.TripId, order.PlanId }
        ).Distinct().ToArrayAsync(ct);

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
        var trip = await LogisticsAccess.TripAsync(
            db, id, actor, true, ct);

        var plans = await (
            from reservation in db.TripReservations
            join line in db.Set<OrderLine>()
                on reservation.OrderLineId equals line.Id
            join order in db.Set<SalesOrder>()
                on line.OrderId equals order.Id
            where reservation.TripId == id &&
                  reservation.State != "Released"
            select order.PlanId
        ).Distinct().OrderBy(p => p).ToArrayAsync(ct);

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
                var vehicle = await scope.Db.Vehicles
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        v => v.Id == value.VehicleId, token)
                    ?? throw CapacityRules.Missing("Vehicle not found.");

                await LogisticsAccess.ProviderAsync(
                    scope.Db, vehicle.ProviderId,
                    actor, "Transport", token);
            },

            async (scope, token) =>
            {
                var vehicle = await scope.Db.Vehicles
                    .AsNoTracking()
                    .SingleAsync(
                        v => v.Id == value.VehicleId, token);

                var provider = await LogisticsAccess.ProviderAsync(
                    scope.Db, vehicle.ProviderId,
                    actor, "Transport", token);

                if (value.MaxGrossG > vehicle.RatedGrossG ||
                    value.MaxCrates > vehicle.RatedCrates)
                {
                    throw CapacityRules.Invalid(
                        "Trip capacity cannot exceed the vehicle's rated limits.");
                }

                await LogisticsAccess.DriverAsync(
                    scope.Db, value.DriverId, provider, token);

                var coordinator = await assignment.ResolveAsync(
                    scope.Db, provider, token);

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

                scope.Db.Trips.Add(trip);
                await scope.Db.SaveChangesAsync(token);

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

                await LogisticsAccess.TripAsync(
                    scope.Db, id, actor, false, token);
            },

            async (scope, token) =>
            {
                var trip = await Repo(scope).LockTripAsync(id, token)
                    ?? throw CapacityRules.Missing("Trip not found.");

                MarketplaceHttp.RequireVersion(tags, trip.Version);

                if (trip.Status is not ("Open" or "Dispatched"))
                    throw CapacityRules.Conflict("This trip is closed.");

                var oldVehicle = await scope.Db.Vehicles
                    .AsNoTracking()
                    .SingleAsync(v => v.Id == trip.VehicleId, token);

                var vehicle = await scope.Db.Vehicles
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        v => v.Id == value.VehicleId, token)
                    ?? throw CapacityRules.Missing("Vehicle not found.");

                if (vehicle.ProviderId != oldVehicle.ProviderId)
                    throw CapacityRules.Invalid(
                        "A trip must stay with its original transport provider.");

                var provider = await LogisticsAccess.ProviderAsync(
                    scope.Db, vehicle.ProviderId,
                    actor, "Transport", token);

                await LogisticsAccess.DriverAsync(
                    scope.Db, value.DriverId, provider, token);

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

                var booked = await scope.Db.TripReservations
                    .AnyAsync(
                        r => r.TripId == id && r.State != "Released",
                        token);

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

                await scope.Db.SaveChangesAsync(token);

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
        var trip = await LogisticsAccess.TripAsync(
            db, id, actor, false, ct);

        var after = MarketplaceHttp.ParseIdCursor(cursor);

        var plans = await db.Set<SalesPlan>()
            .AsNoTracking()
            .Where(p =>
                p.TripId == id &&
                p.Id > after &&
                (p.State == "Draft" || p.State == "Quoted"))
            .OrderBy(p => p.Id)
            .Take(PageSize + 1)
            .ToListAsync(ct);

        var ids = plans.Select(p => p.Id).ToArray();

        var offers = await db.FareOffers.AsNoTracking()
            .Where(f => f.TripId == id && ids.Contains(f.PlanId))
            .OrderByDescending(f => f.Revision)
            .ToListAsync(ct);

        var requests = await (
            from member in db.Set<PlanRequest>()
            join request in db.Requests
                on member.RequestId equals request.Id
            where ids.Contains(member.PlanId) && member.IsActive
            select new
            {
                member.PlanId,
                request.RequestedG,
                request.DeliveryStartUtc,
                request.DeliveryEndUtc
            }
        ).ToArrayAsync(ct);

        var quoted = await (
            from member in db.Set<PlanRequest>()
            join plan in db.Set<SalesPlan>()
                on member.PlanId equals plan.Id
            join quote in db.Set<QuoteVersion>()
                on member.Id equals quote.PlanRequestId
            join line in db.Set<QuoteLine>()
                on quote.Id equals line.QuoteVersionId
            where ids.Contains(plan.Id) &&
                  member.IsActive &&
                  plan.State == "Quoted" &&
                  quote.Round == plan.Round
            select new
            {
                PlanId = plan.Id,
                line.GrossG,
                line.Crates
            }
        ).ToArrayAsync(ct);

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

                await LogisticsAccess.TripAsync(
                    scope.Db, id, actor, false, token);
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

                var plan = await scope.Db.Set<SalesPlan>()
                    .SingleAsync(p => p.Id == input.PlanId, token);

                if (plan.CoordinatorId != trip.CoordinatorId)
                    throw CapacityRules.Conflict(
                        "The plan belongs to another coordinator.");

                var revision = await scope.Db.FareOffers
                    .Where(f => f.PlanId == input.PlanId)
                    .OrderByDescending(f => f.Revision)
                    .Select(f => (int?)f.Revision)
                    .FirstOrDefaultAsync(token) ?? 0;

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

                scope.Db.FareOffers.Add(offer);
                sales.TouchPlan(plan);
                await scope.Db.SaveChangesAsync(token);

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
