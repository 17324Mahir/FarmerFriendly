
using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.BLL.DTOs.Tracking;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.BLL.Services.Tracking;

public sealed class TrackingService(
    HarvestBridgeDbContext reads,
    ICommandRunner commands,
    TimeProvider clock) : ITrackingService
{
    private const int PageSize = 50;

    public async Task<PageDto<DriverTripDto>> DriverTripsAsync(
        CurrentActor actor, string? cursor, CancellationToken ct)
    {
        await RequireLiveActorAsync(reads, actor, ParticipantRoles.Driver, ct);
        var after = MarketplaceHttp.ParseIdCursor(cursor);

        var rows = await (from trip in reads.Trips.AsNoTracking()
                          join vehicle in reads.Vehicles on trip.VehicleId equals vehicle.Id
                          join provider in reads.Providers on vehicle.ProviderId equals provider.Id
                          where trip.Id > after && trip.DriverId == actor.UserId &&
                              provider.CooperativeId == actor.CooperativeId &&
                              provider.Kind == "Transport" && provider.IsActive &&
                              reads.ProviderStaff.Any(staff =>
                                  staff.ProviderId == provider.Id && staff.UserId == actor.UserId)
                          orderby trip.Id
                          select new DriverTripDto
                          {
                              TripId = trip.Id,
                              Destination = trip.Destination,
                              Status = trip.Status,
                              DeliverFromUtc = trip.DeliverFromUtc,
                              SessionId = trip.Status == "Dispatched"
                                  ? reads.TrackingSessions.Where(session =>
                                          session.TripId == trip.Id &&
                                          session.DriverId == actor.UserId &&
                                          session.EndedAtUtc == null &&
                                          session.DriverAssignmentRevision == trip.DriverAssignmentRevision)
                                      .Select(session => (long?)session.Id)
                                      .SingleOrDefault()
                                  : null
                          }).Take(PageSize + 1).ToListAsync(ct);

        return new PageDto<DriverTripDto>
        {
            Items = rows.Take(PageSize).ToList(),
            NextCursor = rows.Count > PageSize
                ? MarketplaceHttp.MakeIdCursor(rows[PageSize - 1].TripId)
                : null
        };
    }

    public Task<CommandResponse> StartAsync(
        long tripId, CurrentActor actor,
        IReadOnlyList<string?> submission, CancellationToken ct)
    {
        MarketplaceHttp.RequireRole(actor, ParticipantRoles.Driver);
        MarketplaceHttp.Positive(tripId, "tripId");
        var key = MarketplaceHttp.ParseSubmissionKey(submission);

        return commands.RunAsync(actor, "tracking.start", tripId, key,
            new { TripId = tripId },
            async (scope, token) =>
            {
                await RequireDriverTripAsync(scope.Db, tripId, actor, token);
            },
            async (scope, token) =>
            {
                var trip = await RequireDriverTripAsync(
                    scope.Db, tripId, actor, token);

                var existing = await scope.Db.TrackingSessions
                    .SingleOrDefaultAsync(session =>
                        session.TripId == tripId &&
                        session.EndedAtUtc == null, token);

                if (existing is not null &&
                    existing.DriverId == actor.UserId &&
                    existing.DriverAssignmentRevision == trip.DriverAssignmentRevision)
                    return new CommandResponse(200, SessionView(existing));

                var now = Now();

                if (existing is not null)
                {
                    await TrackingLifecycle.CloseAsync(
                        scope.Db, tripId, "DriverReassigned", now, token);

                    await scope.Db.SaveChangesAsync(token);
                }

                var session = new TrackingSession
                {
                    TripId = tripId,
                    DriverId = actor.UserId,
                    DriverAssignmentRevision = trip.DriverAssignmentRevision,
                    StartedAtUtc = now
                };

                scope.Db.TrackingSessions.Add(session);
                await scope.Db.SaveChangesAsync(token);

                return new CommandResponse(201, SessionView(session));
            }, ct);
    }

    public async Task<CommandResponse> EndAsync(
        long sessionId, CurrentActor actor,
        IReadOnlyList<string?> submission, CancellationToken ct)
    {
        MarketplaceHttp.RequireRole(actor, ParticipantRoles.Driver);
        var key = MarketplaceHttp.ParseSubmissionKey(submission);
        var tripId = await DiscoverTripAsync(sessionId, ct);

        return await commands.RunAsync(actor, "tracking.end", sessionId, key,
            new { SessionId = sessionId },
            async (scope, token) =>
            {
                await RequireOwnedSessionAsync(
                    scope.Db, tripId, sessionId, actor, token);
            },
            async (scope, token) =>
            {
                var session = await RequireOwnedSessionAsync(
                    scope.Db, tripId, sessionId, actor, token);

                if (session.EndedAtUtc is null)
                {
                    var now = Now();
                    session.EndedAtUtc =
                        now < session.StartedAtUtc ? session.StartedAtUtc : now;
                    session.EndReason = "DriverStopped";
                    await scope.Db.SaveChangesAsync(token);
                }

                return new CommandResponse(200, SessionView(session));
            }, ct);
    }

    public async Task<CommandResponse> FixAsync(
        long sessionId, TrackingFixDto input,
        CurrentActor actor, CancellationToken ct)
    {
        MarketplaceHttp.RequireRole(actor, ParticipantRoles.Driver);
        var fix = Normalize(input);
        var tripId = await DiscoverTripAsync(sessionId, ct);

        return await commands.RunAsync(actor, "tracking.fix", sessionId, null,
            new { fix.SampleId },
            async (scope, token) =>
            {
                await RequireActiveSessionAsync(
                    scope.Db, tripId, sessionId, actor, token);
            },
            async (scope, token) =>
            {
                var session = await RequireActiveSessionAsync(
                    scope.Db, tripId, sessionId, actor, token);

                var now = Now();

                if (fix.CapturedAtUtc < session.StartedAtUtc ||
                    fix.CapturedAtUtc > now)
                {
                    throw MarketplaceHttp.Invalid(
                        "The capture time must be inside this active session and cannot be in the future.",
                        "invalid_capture_time");
                }

                var existing = await scope.Db.TrackingSamples
                    .SingleOrDefaultAsync(sample =>
                        sample.SessionId == sessionId &&
                        sample.SampleId == fix.SampleId, token);

                if (existing is not null)
                {
                    if (existing.CapturedAtUtc != fix.CapturedAtUtc ||
                        existing.Latitude != fix.Latitude ||
                        existing.Longitude != fix.Longitude ||
                        existing.AccuracyM != fix.AccuracyM)
                    {
                        throw new CommandException(
                            409, "sample_conflict",
                            "This sample ID was already used with different values.");
                    }

                    return new CommandResponse(200, FixView(existing));
                }

                var sample = new TrackingSample
                {
                    SessionId = sessionId,
                    SampleId = fix.SampleId,
                    CapturedAtUtc = fix.CapturedAtUtc,
                    ReceivedAtUtc = now,
                    Latitude = fix.Latitude,
                    Longitude = fix.Longitude,
                    AccuracyM = fix.AccuracyM
                };

                scope.Db.TrackingSamples.Add(sample);
                await scope.Db.SaveChangesAsync(token);

                return new CommandResponse(201, FixView(sample));
            }, ct);
    }

    public async Task<object> LatestAsync(
        long tripId, CurrentActor actor, CancellationToken ct)
    {
        await RequireLiveActorAsync(
            reads, actor, ParticipantRoles.Coordinator, ct);

        MarketplaceHttp.Positive(tripId, "tripId");

        var access = await (from trip in reads.Trips.AsNoTracking()
                            join vehicle in reads.Vehicles on trip.VehicleId equals vehicle.Id
                            join provider in reads.Providers on vehicle.ProviderId equals provider.Id
                            where trip.Id == tripId
                            select new
                            {
                                trip.CoordinatorId,
                                provider.CooperativeId
                            }).SingleOrDefaultAsync(ct) ?? throw Missing();

        if (access.CoordinatorId != actor.UserId ||
            access.CooperativeId != actor.CooperativeId)
            throw Forbidden();

        var now = Now();

        var fix = await (from sample in reads.TrackingSamples.AsNoTracking()
                         join session in reads.TrackingSessions
                             on sample.SessionId equals session.Id
                         join trip in reads.Trips on session.TripId equals trip.Id
                         join vehicle in reads.Vehicles on trip.VehicleId equals vehicle.Id
                         join provider in reads.Providers on vehicle.ProviderId equals provider.Id
                         join driver in reads.Users on session.DriverId equals driver.Id
                         join userRole in reads.UserRoles on driver.Id equals userRole.UserId
                         join role in reads.Roles on userRole.RoleId equals role.Id
                         where trip.Id == tripId &&
                             trip.CoordinatorId == actor.UserId &&
                             provider.CooperativeId == actor.CooperativeId &&
                             provider.Kind == "Transport" && provider.IsActive &&
                             trip.Status == "Dispatched" &&
                             session.EndedAtUtc == null &&
                             session.DriverId == trip.DriverId &&
                             session.DriverAssignmentRevision == trip.DriverAssignmentRevision &&
                             driver.IsActive &&
                             driver.CooperativeId == provider.CooperativeId &&
                             role.Name == ParticipantRoles.Driver &&
                             reads.ProviderStaff.Any(staff =>
                                 staff.ProviderId == provider.Id &&
                                 staff.UserId == driver.Id) &&
                             sample.CapturedAtUtc >= session.StartedAtUtc &&
                             sample.CapturedAtUtc <= now
                         orderby sample.CapturedAtUtc descending, sample.Id
                         select new
                         {
                             sample.SessionId,
                             sample.CapturedAtUtc,
                             sample.ReceivedAtUtc,
                             sample.Latitude,
                             sample.Longitude,
                             sample.AccuracyM
                         }).FirstOrDefaultAsync(ct);

        if (fix is null)
            return new { Available = false };

        var age = (int)Math.Min(
            int.MaxValue,
            Math.Max(0, Math.Floor(
                (now - fix.CapturedAtUtc).TotalSeconds)));

        return new TrackingPositionDto
        {
            SessionId = fix.SessionId,
            CapturedAtUtc = fix.CapturedAtUtc,
            ReceivedAtUtc = fix.ReceivedAtUtc,
            Latitude = (double)fix.Latitude,
            Longitude = (double)fix.Longitude,
            AccuracyM = (double)fix.AccuracyM,
            AgeSeconds = age,
            Stale = age >= 60
        };
    }

    private async Task<long> DiscoverTripAsync(
        long sessionId, CancellationToken ct)
    {
        MarketplaceHttp.Positive(sessionId, "sessionId");

        return await reads.TrackingSessions.AsNoTracking()
            .Where(session => session.Id == sessionId)
            .Select(session => (long?)session.TripId)
            .SingleOrDefaultAsync(ct) ?? throw Missing();
    }

    private static async Task<Trip> RequireDriverTripAsync(
        HarvestBridgeDbContext db, long tripId,
        CurrentActor actor, CancellationToken ct)
    {
        MarketplaceHttp.RequireRole(actor, ParticipantRoles.Driver);

        var trip = await new LogisticsRepository(db)
            .LockTripAsync(tripId, ct) ?? throw Missing();

        var provider = await ProviderAsync(db, trip, ct);

        if (trip.DriverId != actor.UserId ||
            provider.CooperativeId != actor.CooperativeId ||
            !provider.IsActive ||
            provider.Kind != "Transport" ||
            !await db.ProviderStaff.AnyAsync(
                staff => staff.ProviderId == provider.Id &&
                         staff.UserId == actor.UserId, ct))
            throw Forbidden();

        if (trip.Status != "Dispatched")
        {
            throw new CommandException(
                409, "tracking_unavailable",
                "Sharing is available only while this trip is dispatched.");
        }

        return trip;
    }

    private static async Task<TrackingSession> RequireActiveSessionAsync(
        HarvestBridgeDbContext db, long tripId,
        long sessionId, CurrentActor actor, CancellationToken ct)
    {
        var trip = await RequireDriverTripAsync(
            db, tripId, actor, ct);

        var session = await new LogisticsRepository(db)
            .LockSessionAsync(sessionId, ct) ?? throw Missing();

        if (session.TripId != tripId)
            throw Missing();

        if (session.DriverId != actor.UserId)
            throw Forbidden();

        if (session.EndedAtUtc is not null ||
            session.DriverAssignmentRevision != trip.DriverAssignmentRevision)
        {
            throw new CommandException(
                409, "tracking_session_ended",
                "This sharing session has ended. Start a new session after consent.");
        }

        return session;
    }

    private static async Task<TrackingSession> RequireOwnedSessionAsync(
        HarvestBridgeDbContext db, long tripId,
        long sessionId, CurrentActor actor, CancellationToken ct)
    {
        var repository = new LogisticsRepository(db);

        var trip = await repository.LockTripAsync(
            tripId, ct) ?? throw Missing();

        var provider = await ProviderAsync(db, trip, ct);

        var session = await repository.LockSessionAsync(
            sessionId, ct) ?? throw Missing();

        if (session.TripId != tripId)
            throw Missing();

        if (session.DriverId != actor.UserId ||
            provider.CooperativeId != actor.CooperativeId)
            throw Forbidden();

        return session;
    }

    private static Task<Provider> ProviderAsync(
        HarvestBridgeDbContext db, Trip trip, CancellationToken ct) =>
        (from vehicle in db.Vehicles
         join provider in db.Providers
             on vehicle.ProviderId equals provider.Id
         where vehicle.Id == trip.VehicleId
         select provider).SingleAsync(ct);

    private static async Task RequireLiveActorAsync(
        HarvestBridgeDbContext db, CurrentActor actor,
        string expectedRole, CancellationToken ct)
    {
        MarketplaceHttp.RequireRole(actor, expectedRole);

        if (!await (from user in db.Users
                    join membership in db.UserRoles
                        on user.Id equals membership.UserId
                    join role in db.Roles
                        on membership.RoleId equals role.Id
                    where user.Id == actor.UserId &&
                        user.CooperativeId == actor.CooperativeId &&
                        user.IsActive && role.Name == expectedRole
                    select user.Id).AnyAsync(ct))
            throw Forbidden();
    }

    private static NormalizedFix Normalize(TrackingFixDto input)
    {
        if (input.SampleId == Guid.Empty)
            throw MarketplaceHttp.Invalid(
                "Supply a nonempty UUID sampleId.");

        var captured = MarketplaceHttp.NormalizeUtc(
            input.CapturedAtUtc, "capturedAtUtc");

        var latitude = Coordinate(
            input.Latitude, -90, 90, 6, "latitude");

        var longitude = Coordinate(
            input.Longitude, -180, 180, 6, "longitude");

        var accuracy = Coordinate(
            input.AccuracyM, 0, 99999999.99, 2, "accuracyM");

        return new NormalizedFix(
            input.SampleId, captured, latitude, longitude, accuracy);
    }

    private static decimal Coordinate(
        double? value, double minimum, double maximum,
        int places, string field)
    {
        if (!value.HasValue ||
            !double.IsFinite(value.Value) ||
            value.Value < minimum ||
            value.Value > maximum)
        {
            throw MarketplaceHttp.Invalid(
                $"Supply a finite {field} between {minimum} and {maximum}.");
        }

        return decimal.Round(
            (decimal)value.Value, places,
            MidpointRounding.AwayFromZero);
    }

    private DateTime Now() =>
        MarketplaceHttp.NormalizeUtc(
            clock.GetUtcNow().UtcDateTime, "server time");

    private static TrackingSessionDto SessionView(
        TrackingSession session) => new()
        {
            SessionId = session.Id,
            TripId = session.TripId,
            StartedAtUtc = session.StartedAtUtc,
            EndedAtUtc = session.EndedAtUtc,
            EndReason = session.EndReason
        };

    private static TrackingFixResultDto FixView(
        TrackingSample sample) => new()
        {
            SessionId = sample.SessionId,
            SampleId = sample.SampleId,
            ReceivedAtUtc = sample.ReceivedAtUtc
        };

    private static CommandException Forbidden() =>
        new(403, "forbidden", "Access denied.");

    private static CommandException Missing() =>
        new(404, "not_found",
            "Trip or sharing session not found.");

    private sealed record NormalizedFix(
        Guid SampleId,
        DateTime CapturedAtUtc,
        decimal Latitude,
        decimal Longitude,
        decimal AccuracyM);
}
