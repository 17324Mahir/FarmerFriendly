using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.BLL.DTOs.Tracking;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Tracking;

public sealed class TrackingService(
    TrackingRepository tracking,
    LogisticsRepository logistics,
    ICommandRunner commands,
    TimeProvider clock) : ITrackingService
{
    private const int PageSize = 50;

    public async Task<PageDto<DriverTripDto>> DriverTripsAsync(
        CurrentActor actor, string? cursor, CancellationToken ct)
    {
        await RequireLiveActorAsync(actor, ParticipantRoles.Driver, ct);
        var after = MarketplaceHttp.ParseIdCursor(cursor);

        var rows = await tracking.ListDriverTripsAsync(
            actor.UserId, actor.CooperativeId, after, PageSize + 1, ct);

        return new PageDto<DriverTripDto>
        {
            Items = rows.Take(PageSize).Select(row => new DriverTripDto
            {
                TripId = row.TripId,
                Destination = row.Destination,
                Status = row.Status,
                DeliverFromUtc = row.DeliverFromUtc,
                SessionId = row.SessionId
            }).ToList(),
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

                var sessions = new TrackingRepository(scope.Db);
                var existing = await sessions.FindOpenSessionAsync(tripId, token);

                if (existing is not null &&
                    existing.DriverId == actor.UserId &&
                    existing.DriverAssignmentRevision == trip.DriverAssignmentRevision)
                    return new CommandResponse(200, SessionView(existing));

                var now = Now();

                if (existing is not null)
                {
                    await TrackingLifecycle.CloseAsync(
                        scope.Db, tripId, "DriverReassigned", now, token);
                    await sessions.SaveChangesAsync(token);
                }

                var session = new TrackingSession
                {
                    TripId = tripId,
                    DriverId = actor.UserId,
                    DriverAssignmentRevision = trip.DriverAssignmentRevision,
                    StartedAtUtc = now
                };

                sessions.Add(session);
                await sessions.SaveChangesAsync(token);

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
                    await new TrackingRepository(scope.Db).SaveChangesAsync(token);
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

                var samples = new TrackingRepository(scope.Db);
                var existing = await samples.FindSampleAsync(sessionId, fix.SampleId, token);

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

                samples.Add(sample);
                await samples.SaveChangesAsync(token);

                return new CommandResponse(201, FixView(sample));
            }, ct);
    }

    public async Task<object> LatestAsync(
        long tripId, CurrentActor actor, CancellationToken ct)
    {
        await RequireLiveActorAsync(actor, ParticipantRoles.Coordinator, ct);

        MarketplaceHttp.Positive(tripId, "tripId");

        var access = await tracking.FindTripCoordinatorAsync(tripId, ct) ?? throw Missing();

        if (access.CoordinatorId != actor.UserId ||
            access.CooperativeId != actor.CooperativeId)
            throw Forbidden();

        var now = Now();

        var fix = await tracking.FindLatestSampleAsync(
            tripId, actor.UserId, actor.CooperativeId, now, ct);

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

        return await tracking.FindSessionTripIdAsync(sessionId, ct) ?? throw Missing();
    }

    private static async Task<Trip> RequireDriverTripAsync(
        HarvestBridgeDbContext db, long tripId,
        CurrentActor actor, CancellationToken ct)
    {
        MarketplaceHttp.RequireRole(actor, ParticipantRoles.Driver);

        var repository = new LogisticsRepository(db);
        var trip = await repository.LockTripAsync(tripId, ct) ?? throw Missing();

        var provider = await repository.GetVehicleProviderAsync(trip.VehicleId, ct);

        if (trip.DriverId != actor.UserId ||
            provider.CooperativeId != actor.CooperativeId ||
            !provider.IsActive ||
            provider.Kind != "Transport" ||
            !await repository.IsProviderStaffAsync(provider.Id, actor.UserId, ct))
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

        var provider = await repository.GetVehicleProviderAsync(trip.VehicleId, ct);

        var session = await repository.LockSessionAsync(
            sessionId, ct) ?? throw Missing();

        if (session.TripId != tripId)
            throw Missing();

        if (session.DriverId != actor.UserId ||
            provider.CooperativeId != actor.CooperativeId)
            throw Forbidden();

        return session;
    }

    private async Task RequireLiveActorAsync(
        CurrentActor actor, string expectedRole, CancellationToken ct)
    {
        MarketplaceHttp.RequireRole(actor, expectedRole);

        if (!await logistics.HasActiveRoleAsync(
                actor.UserId, actor.CooperativeId, expectedRole, ct))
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
