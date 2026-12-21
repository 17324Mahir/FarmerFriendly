using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HarvestBridge.BLL.DTOs.Tracking;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Logistics;

public sealed class TrackingTests
{
    [Fact]
    public async Task Only_the_assigned_provider_driver_can_start_and_only_the_assigned_coordinator_can_read()
    {
        await using var api = new TrackingApi();
        await api.InitializeAsync();
        using var anonymous = await api.BrowserAsync();
        using var buyer = await api.BrowserAsync("buyer");
        using var otherDriver = await api.BrowserAsync("other-driver");
        using var alienDriver = await api.BrowserAsync("alien-driver");
        using var otherCoordinator = await api.BrowserAsync("other-coordinator");
        using var coordinator = await api.BrowserAsync("coordinator");

        using var unauthenticated = await anonymous.PostAsync(StartPath(api), new { });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        foreach (var denied in new[] { buyer, otherDriver, alienDriver })
        {
            using var response = await denied.PostAsync(StartPath(api), new { });
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        foreach (var denied in new[] { buyer, otherDriver, otherCoordinator })
        {
            using var response = await denied.GetAsync(PositionPath(api));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.DoesNotContain("latitude", await response.Content.ReadAsStringAsync());
        }
        using var available = await coordinator.GetAsync(PositionPath(api));
        Assert.Equal(HttpStatusCode.OK, available.StatusCode);
        AssertUnavailable(await Json(available));
        Assert.True(available.Headers.CacheControl?.Private);
        Assert.True(available.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Open_trip_cannot_share_and_start_requires_a_submission_key()
    {
        await using var api = new TrackingApi();
        await api.InitializeAsync("Open");
        using var driver = await api.BrowserAsync("driver");
        using var missingKey = await driver.PostAsync(StartPath(api), new { }, includeKey: false);
        Assert.Equal(HttpStatusCode.BadRequest, missingKey.StatusCode);
        using var beforeDispatch = await driver.PostAsync(StartPath(api), new { });
        Assert.Equal(HttpStatusCode.Conflict, beforeDispatch.StatusCode);
        Assert.Equal(0, await api.InspectAsync(db => db.TrackingSessions.CountAsync()));
    }

    [Fact]
    public async Task Repeated_start_uses_one_open_consent_session_and_does_not_expose_coordinates_in_driver_lists()
    {
        await using var api = new TrackingApi();
        await api.InitializeAsync();
        using var driver = await api.BrowserAsync("driver");
        var key = Guid.NewGuid();
        var first = await StartAsync(api, driver, key);
        using var repeated = await driver.PostAsync(StartPath(api), new { }, key);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(first, Id(await Json(repeated), "sessionId"));
        using var anotherKey = await driver.PostAsync(StartPath(api), new { });
        Assert.Equal(HttpStatusCode.OK, anotherKey.StatusCode);
        Assert.Equal(first, Id(await Json(anotherKey), "sessionId"));
        Assert.Equal(1, await api.InspectAsync(db => db.TrackingSessions.CountAsync()));

        using var assigned = await driver.GetAsync("/api/v1/driver/trips");
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        var body = await Json(assigned);
        var trip = Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal(api.TripId, Id(trip, "tripId"));
        Assert.Equal(first, Id(trip, "sessionId"));
        Assert.False(trip.TryGetProperty("latitude", out _));
        Assert.False(trip.TryGetProperty("longitude", out _));
    }

    [Fact]
    public async Task Sample_replay_compares_normalized_values_and_does_not_use_commercial_replay_storage()
    {
        await using var api = new TrackingApi();
        await api.InitializeAsync();
        using var driver = await api.BrowserAsync("driver");
        using var coordinator = await api.BrowserAsync("coordinator");
        var session = await StartAsync(api, driver);
        var sample = Fix(api, latitude: 23.12345671, longitude: -90.98765431, accuracy: 4.125);
        using var created = await driver.PostAsync(FixPath(session), sample);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var original = await Json(created);
        Assert.False(original.TryGetProperty("latitude", out _));

        sample.Latitude = 23.12345672;
        using var replay = await driver.PostAsync(FixPath(session), sample);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(original.GetProperty("receivedAtUtc").GetString(),
            (await Json(replay)).GetProperty("receivedAtUtc").GetString());

        sample.Longitude = 20;
        using var conflict = await driver.PostAsync(FixPath(session), sample);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(1, await api.InspectAsync(db => db.TrackingSamples.CountAsync()));
        Assert.Equal(0, await api.InspectAsync(db => db.Set<CommandResult>()
            .CountAsync(command => command.Operation == "tracking.fix")));

        using var position = await coordinator.GetAsync(PositionPath(api));
        var result = await Json(position);
        Assert.True(result.GetProperty("available").GetBoolean());
        Assert.Equal(JsonValueKind.Number, result.GetProperty("latitude").ValueKind);
        Assert.Equal(23.123457, result.GetProperty("latitude").GetDouble(), 6);
        Assert.Equal(-90.987654, result.GetProperty("longitude").GetDouble(), 6);
        Assert.Equal(4.13, result.GetProperty("accuracyM").GetDouble(), 2);
    }

    [Fact]
    public async Task Delayed_upload_and_equal_timestamp_do_not_move_the_map_backwards()
    {
        await using var api = new TrackingApi();
        await api.InitializeAsync();
        using var driver = await api.BrowserAsync("driver");
        using var coordinator = await api.BrowserAsync("coordinator");
        var session = await StartAsync(api, driver);
        var started = api.Clock.Now.UtcDateTime;
        api.Clock.Advance(TimeSpan.FromSeconds(30));

        var newest = Fix(api, latitude: 24);
        newest.CapturedAtUtc = started.AddSeconds(20);
        using var first = await driver.PostAsync(FixPath(session), newest);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var delayed = Fix(api, latitude: 25);
        delayed.CapturedAtUtc = started.AddSeconds(10);
        using var late = await driver.PostAsync(FixPath(session), delayed);
        Assert.Equal(HttpStatusCode.Created, late.StatusCode);

        var sameTime = Fix(api, latitude: 26);
        sameTime.CapturedAtUtc = newest.CapturedAtUtc;
        using var tied = await driver.PostAsync(FixPath(session), sameTime);
        Assert.Equal(HttpStatusCode.Created, tied.StatusCode);

        using var position = await coordinator.GetAsync(PositionPath(api));
        var result = await Json(position);
        Assert.Equal(24, result.GetProperty("latitude").GetDouble());
        Assert.Equal(10, result.GetProperty("ageSeconds").GetInt32());
        Assert.False(result.GetProperty("stale").GetBoolean());
        api.Clock.Advance(TimeSpan.FromSeconds(50));
        using var stale = await coordinator.GetAsync(PositionPath(api));
        Assert.True((await Json(stale)).GetProperty("stale").GetBoolean());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task Samples_outside_the_session_or_in_the_future_are_rejected(int direction)
    {
        await using var api = new TrackingApi();
        await api.InitializeAsync();
        using var driver = await api.BrowserAsync("driver");
        var session = await StartAsync(api, driver);
        var sample = Fix(api);
        sample.CapturedAtUtc = api.Clock.Now.UtcDateTime.AddMilliseconds(direction);
        using var response = await driver.PostAsync(FixPath(session), sample);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await api.InspectAsync(db => db.TrackingSamples.CountAsync()));
    }

    [Theory]
    [InlineData(91, 0, 1)]
    [InlineData(-91, 0, 1)]
    [InlineData(0, 181, 1)]
    [InlineData(0, -181, 1)]
    [InlineData(0, 0, -1)]
    [InlineData(0, 0, 100000000)]
    public async Task Invalid_coordinates_and_accuracy_are_rejected(double latitude, double longitude, double accuracy)
    {
        await using var api = new TrackingApi();
        await api.InitializeAsync();
        using var driver = await api.BrowserAsync("driver");
        var session = await StartAsync(api, driver);
        using var response = await driver.PostAsync(FixPath(session), Fix(api, latitude, longitude, accuracy));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await api.InspectAsync(db => db.TrackingSamples.CountAsync()));
    }

    [Fact]
    public async Task Missing_coordinates_empty_sample_ID_and_timestamp_without_zone_are_rejected()
    {
        await using var api = new TrackingApi();
        await api.InitializeAsync();
        using var driver = await api.BrowserAsync("driver");
        var session = await StartAsync(api, driver);
        var missingLatitude = Fix(api);
        missingLatitude.Latitude = null;
        using var missing = await driver.PostAsync(FixPath(session), missingLatitude);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        var emptyId = Fix(api);
        emptyId.SampleId = Guid.Empty;
        using var invalidId = await driver.PostAsync(FixPath(session), emptyId);
        Assert.Equal(HttpStatusCode.BadRequest, invalidId.StatusCode);
        using var ambiguousTime = await driver.PostAsync(FixPath(session), new
        {
            sampleId = Guid.NewGuid(),
            capturedAtUtc = "2030-01-10T08:00:00",
            latitude = 23.0,
            longitude = 90.0,
            accuracyM = 4.0
        });
        Assert.Equal(HttpStatusCode.BadRequest, ambiguousTime.StatusCode);
    }

    [Fact]
    public async Task Explicit_stop_clears_coordinates_rejects_old_replays_and_renewed_consent_starts_empty()
    {
        await using var api = new TrackingApi();
        await api.InitializeAsync();
        using var driver = await api.BrowserAsync("driver");
        using var coordinator = await api.BrowserAsync("coordinator");
        var oldSession = await StartAsync(api, driver);
        var sample = Fix(api);
        var sampleKey = Guid.NewGuid();
        using var uploaded = await driver.PostAsync(FixPath(oldSession), sample, sampleKey);
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);

        var endKey = Guid.NewGuid();
        using var stopped = await driver.PostAsync(EndPath(oldSession), new { }, endKey);
        Assert.Equal(HttpStatusCode.OK, stopped.StatusCode);
        using var stopReplay = await driver.PostAsync(EndPath(oldSession), new { }, endKey);
        Assert.Equal(HttpStatusCode.OK, stopReplay.StatusCode);
        using var afterStop = await coordinator.GetAsync(PositionPath(api));
        AssertUnavailable(await Json(afterStop));
        using var oldReplay = await driver.PostAsync(FixPath(oldSession), sample, sampleKey);
        Assert.Equal(HttpStatusCode.Conflict, oldReplay.StatusCode);

        api.Clock.Advance(TimeSpan.FromSeconds(1));
        var renewed = await StartAsync(api, driver);
        Assert.NotEqual(oldSession, renewed);
        using var freshMap = await coordinator.GetAsync(PositionPath(api));
        AssertUnavailable(await Json(freshMap));
        using var current = await driver.PostAsync(FixPath(renewed), Fix(api, latitude: 25));
        Assert.Equal(HttpStatusCode.Created, current.StatusCode);
        using var afterFix = await coordinator.GetAsync(PositionPath(api));
        Assert.Equal(25, (await Json(afterFix)).GetProperty("latitude").GetDouble());
        Assert.Equal(2, await api.InspectAsync(db => db.TrackingSamples.CountAsync()));
    }

    [Fact]
    public async Task Driver_reassignment_and_return_to_the_same_driver_do_not_reuse_old_consent()
    {
        await using var api = new TrackingApi();
        await api.InitializeAsync();
        using var driver = await api.BrowserAsync("driver");
        using var other = await api.BrowserAsync("other-driver");
        using var coordinator = await api.BrowserAsync("coordinator");
        var oldSession = await StartAsync(api, driver);
        using var original = await driver.PostAsync(FixPath(oldSession), Fix(api));
        Assert.Equal(HttpStatusCode.Created, original.StatusCode);
        await api.ChangeTripAsync(driver: "other-driver");

        using var unavailable = await coordinator.GetAsync(PositionPath(api));
        AssertUnavailable(await Json(unavailable));
        using var staleDriver = await driver.PostAsync(FixPath(oldSession), Fix(api));
        Assert.Equal(HttpStatusCode.Forbidden, staleDriver.StatusCode);
        using var intruder = await other.PostAsync(FixPath(oldSession), Fix(api));
        Assert.Equal(HttpStatusCode.Forbidden, intruder.StatusCode);
        await api.ChangeTripAsync(driver: "driver");
        using var sameDriverOldConsent = await driver.PostAsync(FixPath(oldSession), Fix(api));
        Assert.Equal(HttpStatusCode.Conflict, sameDriverOldConsent.StatusCode);
        var renewed = await StartAsync(api, driver);
        Assert.NotEqual(oldSession, renewed);
        var revision = await api.InspectAsync(db => db.TrackingSessions
            .Where(session => session.Id == renewed).Select(session => session.DriverAssignmentRevision).SingleAsync());
        Assert.Equal(3, revision);
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Cancelled")]
    public async Task Closing_a_trip_clears_the_map_but_preserves_historical_samples(string status)
    {
        await using var api = new TrackingApi();
        await api.InitializeAsync();
        using var driver = await api.BrowserAsync("driver");
        using var coordinator = await api.BrowserAsync("coordinator");
        var session = await StartAsync(api, driver);
        using var sample = await driver.PostAsync(FixPath(session), Fix(api));
        Assert.Equal(HttpStatusCode.Created, sample.StatusCode);
        await api.ChangeTripAsync(status: status);

        using var latest = await coordinator.GetAsync(PositionPath(api));
        AssertUnavailable(await Json(latest));
        using var upload = await driver.PostAsync(FixPath(session), Fix(api));
        Assert.Equal(HttpStatusCode.Conflict, upload.StatusCode);
        using var stop = await driver.PostAsync(EndPath(session), new { });
        Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        Assert.Equal(1, await api.InspectAsync(db => db.TrackingSamples.CountAsync()));
        Assert.Equal(0, await api.InspectAsync(db => db.TrackingSessions.CountAsync(s => s.EndedAtUtc == null)));
    }

    [Fact]
    public async Task Revoked_provider_membership_hides_the_fix_and_blocks_uploads_but_allows_consent_withdrawal()
    {
        await using var api = new TrackingApi();
        await api.InitializeAsync();
        using var driver = await api.BrowserAsync("driver");
        using var coordinator = await api.BrowserAsync("coordinator");
        var session = await StartAsync(api, driver);
        using var original = await driver.PostAsync(FixPath(session), Fix(api));
        Assert.Equal(HttpStatusCode.Created, original.StatusCode);
        await api.InspectAsync(async db =>
        {
            var staff = await db.ProviderStaff.SingleAsync(row =>
                row.ProviderId == TrackingApi.ProviderId && row.UserId == api.UserId("driver"));
            db.ProviderStaff.Remove(staff);
            return await db.SaveChangesAsync();
        });

        using var latest = await coordinator.GetAsync(PositionPath(api));
        AssertUnavailable(await Json(latest));
        using var upload = await driver.PostAsync(FixPath(session), Fix(api));
        Assert.Equal(HttpStatusCode.Forbidden, upload.StatusCode);
        using var assignments = await driver.GetAsync("/api/v1/driver/trips");
        Assert.Empty((await Json(assignments)).GetProperty("items").EnumerateArray());
        using var end = await driver.PostAsync(EndPath(session), new { });
        Assert.Equal(HttpStatusCode.OK, end.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disabled_driver_or_revoked_driver_role_cannot_keep_publishing_or_showing_a_position(bool removeRole)
    {
        await using var api = new TrackingApi();
        await api.InitializeAsync();
        using var driver = await api.BrowserAsync("driver");
        using var coordinator = await api.BrowserAsync("coordinator");
        var session = await StartAsync(api, driver);
        using var original = await driver.PostAsync(FixPath(session), Fix(api));
        Assert.Equal(HttpStatusCode.Created, original.StatusCode);
        await api.InspectAsync(async db =>
        {
            var driverId = api.UserId("driver");
            if (removeRole)
            {
                var membership = await db.UserRoles.SingleAsync(row => row.UserId == driverId);
                db.UserRoles.Remove(membership);
            }
            else
            {
                var user = await db.Users.SingleAsync(row => row.Id == driverId);
                user.IsActive = false;
            }
            return await db.SaveChangesAsync();
        });

        using var latest = await coordinator.GetAsync(PositionPath(api));
        AssertUnavailable(await Json(latest));
        using var denied = await driver.PostAsync(FixPath(session), Fix(api));
        Assert.Contains(denied.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
        Assert.Equal(1, await api.InspectAsync(db => db.TrackingSamples.CountAsync()));
    }

    private static TrackingFixDto Fix(TrackingApi api, double latitude = 23.810331,
        double longitude = 90.412521, double accuracy = 5.25) => new()
        {
            SampleId = Guid.NewGuid(),
            CapturedAtUtc = api.Clock.Now.UtcDateTime,
            Latitude = latitude,
            Longitude = longitude,
            AccuracyM = accuracy
        };
    private static async Task<long> StartAsync(TrackingApi api, TrackingBrowser driver, Guid? key = null)
    {
        using var response = await driver.PostAsync(StartPath(api), new { }, key);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Id(await Json(response), "sessionId");
    }
    private static string StartPath(TrackingApi api) => $"/api/v1/trips/{api.TripId}/tracking-sessions";
    private static string PositionPath(TrackingApi api) => $"/api/v1/trips/{api.TripId}/latest-position";
    private static string FixPath(long id) => $"/api/v1/tracking-sessions/{id}/fixes";
    private static string EndPath(long id) => $"/api/v1/tracking-sessions/{id}/end";
    private static long Id(JsonElement body, string property) => long.Parse(body.GetProperty(property).GetString()!);
    private static Task<JsonElement> Json(HttpResponseMessage response) => response.Content.ReadFromJsonAsync<JsonElement>();
    private static void AssertUnavailable(JsonElement response)
    {
        Assert.False(response.GetProperty("available").GetBoolean());
        Assert.Single(response.EnumerateObject());
        Assert.False(response.TryGetProperty("latitude", out _));
        Assert.False(response.TryGetProperty("longitude", out _));
    }
}