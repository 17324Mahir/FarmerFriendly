using System.Globalization;
using System.Net;
using System.Text.Json;
using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests.Logistics;

public sealed class LogisticsCapacityTests
{
    [Fact]
    public async Task Driver_dropdown_requires_transport_role_and_is_provider_scoped()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        using var anonymous = await api.BrowserAsync();
        using var buyer = await api.BrowserAsync("buyer");
        using var transport = await api.BrowserAsync("transport");
        using var otherTransport = await api.BrowserAsync("other-transport");

        await anonymous.SendAsync(HttpMethod.Get, "drivers", HttpStatusCode.Unauthorized);
        await buyer.SendAsync(HttpMethod.Get, "drivers", HttpStatusCode.Forbidden);

        var ownDrivers = await transport.SendAsync(HttpMethod.Get, "drivers", HttpStatusCode.OK);
        Assert.Equal(new[] { api.UserId("driver") }, DriverIds(ownDrivers));
        var driver = Assert.Single(ownDrivers.Body.GetProperty("items").EnumerateArray());
        Assert.Equal(2, driver.EnumerateObject().Count());
        Assert.Equal(api.UserId("driver"), driver.GetProperty("id").GetInt32());
        Assert.Equal("driver", driver.GetProperty("displayName").GetString());
        Assert.Null(ownDrivers.Body.GetProperty("nextCursor").GetString());

        var otherProviderDrivers = await otherTransport.SendAsync(
            HttpMethod.Get, "drivers", HttpStatusCode.OK);
        Assert.Equal(new[] { api.UserId("other-driver") }, DriverIds(otherProviderDrivers));
        Assert.DoesNotContain(api.UserId("other-driver"), DriverIds(ownDrivers));
    }

    [Fact]
    public async Task Driver_dropdown_paginates_beyond_fifty_results()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        await api.SeedDriversAsync(50);
        using var transport = await api.BrowserAsync("transport");

        var first = await transport.SendAsync(HttpMethod.Get, "drivers", HttpStatusCode.OK);
        Assert.Equal(50, first.Body.GetProperty("items").GetArrayLength());
        var cursor = first.Body.GetProperty("nextCursor").GetString();
        Assert.False(string.IsNullOrEmpty(cursor));

        var second = await transport.SendAsync(
            HttpMethod.Get, "drivers?cursor=" + Uri.EscapeDataString(cursor!), HttpStatusCode.OK);
        Assert.Single(second.Body.GetProperty("items").EnumerateArray());
        Assert.Null(second.Body.GetProperty("nextCursor").GetString());
        Assert.Equal(
            51,
            first.Body.GetProperty("items").GetArrayLength() +
            second.Body.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Catalogs_and_writes_follow_current_provider_membership_and_participant_role()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        using var anonymous = await api.BrowserAsync();
        using var buyer = await api.BrowserAsync("buyer");
        using var transport = await api.BrowserAsync("transport");
        using var storage = await api.BrowserAsync("storage");
        using var otherTransport = await api.BrowserAsync("other-transport");
        using var otherStorage = await api.BrowserAsync("other-storage");
        using var coordinator = await api.BrowserAsync("coordinator");
        await anonymous.SendAsync(HttpMethod.Get, "providers", HttpStatusCode.Unauthorized);
        await buyer.SendAsync(HttpMethod.Get, "providers", HttpStatusCode.Forbidden);
        Assert.Equal(new long[] { 1 }, Ids(await transport.SendAsync(HttpMethod.Get, "providers", HttpStatusCode.OK), "providerId"));
        Assert.Equal(new long[] { 3 }, Ids(await storage.SendAsync(HttpMethod.Get, "providers", HttpStatusCode.OK), "providerId"));
        Assert.Equal(new long[] { 1, 2, 3, 4 }, Ids(await coordinator.SendAsync(HttpMethod.Get, "providers", HttpStatusCode.OK), "providerId"));
        Assert.Empty(Ids(await otherTransport.SendAsync(HttpMethod.Get, "vehicles", HttpStatusCode.OK), "vehicleId"));
        Assert.Empty(Ids(await otherStorage.SendAsync(HttpMethod.Get, "storage-profiles", HttpStatusCode.OK), "profileId"));
        await otherTransport.SendAsync(HttpMethod.Get, $"trips/{api.TripId}", HttpStatusCode.Forbidden);
        await otherTransport.SendAsync(HttpMethod.Post, "vehicles", HttpStatusCode.Forbidden,
            new VehicleInput(1, "FOREIGN-VEHICLE", 100000, 5));
        await otherStorage.SendAsync(HttpMethod.Put, DayPath(api.BayId, api.Today), HttpStatusCode.Forbidden,
            new BayDayInput(api.ProfileId, 400000, 20));

        await api.InspectAsync(async db =>
        {
            db.ProviderStaff.Remove(await db.ProviderStaff.SingleAsync(s =>
                s.ProviderId == 1 && s.UserId == api.UserId("transport")));
            return await db.SaveChangesAsync();
        });
        Assert.Empty(Ids(await transport.SendAsync(HttpMethod.Get, "vehicles", HttpStatusCode.OK), "vehicleId"));
        await transport.SendAsync(HttpMethod.Post, "vehicles", HttpStatusCode.Forbidden,
            new VehicleInput(1, "REVOKED-VEHICLE", 100000, 5));
        Assert.Equal(1, await api.InspectAsync(db => db.Vehicles.CountAsync()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_disabled_operator_or_revoked_role_cannot_keep_using_an_existing_cookie(bool removeRole)
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        using var transport = await api.BrowserAsync("transport");
        await transport.SendAsync(HttpMethod.Get, "vehicles", HttpStatusCode.OK);
        await api.InspectAsync(async db =>
        {
            var id = api.UserId("transport");
            if (removeRole)
                db.UserRoles.Remove(await db.UserRoles.SingleAsync(r => r.UserId == id));
            else
                (await db.Users.SingleAsync(u => u.Id == id)).IsActive = false;
            return await db.SaveChangesAsync();
        });
        await transport.SendAsync(HttpMethod.Post, "vehicles", HttpStatusCode.Unauthorized,
            new VehicleInput(1, "STALE-LOGIN", 100000, 5));
        Assert.Equal(1, await api.InspectAsync(db => db.Vehicles.CountAsync()));
    }

    [Fact]
    public async Task Vehicle_publication_requires_a_key_and_replays_without_duplicate_capacity()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        using var transport = await api.BrowserAsync("transport");
        var input = new VehicleInput(1, "  dhaka-test-02  ", 800000, 40);
        var missing = await transport.SendAsync(HttpMethod.Post, "vehicles", HttpStatusCode.BadRequest,
            input, includeKey: false);
        Assert.Equal("invalid_submission_key", missing.Text("code"));
        var key = Guid.NewGuid();
        var first = await transport.SendAsync(HttpMethod.Post, "vehicles", HttpStatusCode.Created, input, key: key);
        var replay = await transport.SendAsync(HttpMethod.Post, "vehicles", HttpStatusCode.OK,
            input with { Registration = "DHAKA-TEST-02" }, key: key);
        Assert.Equal("DHAKA-TEST-02", first.Text("registration"));
        Assert.Equal(first.Body.GetRawText(), replay.Body.GetRawText());
        Assert.Equal(first.RequiredTag, replay.RequiredTag);
        var changed = await transport.SendAsync(HttpMethod.Post, "vehicles", HttpStatusCode.Conflict,
            input with { RatedCrates = 41 }, key: key);
        Assert.Equal("idempotency_conflict", changed.Text("code"));
        var duplicate = await transport.SendAsync(HttpMethod.Post, "vehicles", HttpStatusCode.Conflict, input);
        Assert.Equal("vehicle_exists", duplicate.Text("code"));
        Assert.Equal(2, await api.InspectAsync(db => db.Vehicles.CountAsync()));

        await api.InspectAsync(async db =>
        {
            db.ProviderStaff.Remove(await db.ProviderStaff.SingleAsync(s =>
                s.ProviderId == 1 && s.UserId == api.UserId("transport")));
            return await db.SaveChangesAsync();
        });
        await transport.SendAsync(HttpMethod.Post, "vehicles", HttpStatusCode.Forbidden, input, key: key);
    }

    [Fact]
    public async Task Profile_revisions_preserve_old_crop_approval_and_reject_foreign_or_inactive_crops()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        var crops = await api.InspectAsync(async db =>
        {
            var approved = new Crop { Name = "Second approved fixture crop" };
            var inactive = new Crop { Name = "Inactive fixture crop", IsActive = false };
            db.Crops.AddRange(approved, inactive);
            await db.SaveChangesAsync();
            return (Approved: approved.Id, Inactive: inactive.Id);
        });
        using var storage = await api.BrowserAsync("storage");
        using var coordinator = await api.BrowserAsync("coordinator");
        var input = new StorageProfileInput(3, 1, "crop-approval", "VentilatedCrates");
        var first = await storage.SendAsync(HttpMethod.Post, "storage-profiles", HttpStatusCode.Created, input);
        var revised = input with { CropId = crops.Approved, FactoryKind = "CoveredDry", ExpectedRevision = 1 };
        var second = await storage.SendAsync(HttpMethod.Post, "storage-profiles", HttpStatusCode.Created, revised);
        Assert.NotEqual(first.Text("profileId"), second.Text("profileId"));
        Assert.Equal(2, second.Body.GetProperty("revision").GetInt32());
        Assert.Equal(crops.Approved, Id(second.Body, "cropId"));
        Assert.NotEmpty(second.Body.GetProperty("checklist").EnumerateArray());
        var stale = await storage.SendAsync(HttpMethod.Post, "storage-profiles", HttpStatusCode.Conflict, revised);
        Assert.Equal("profile_revision", stale.Text("code"));
        await storage.SendAsync(HttpMethod.Post, "storage-profiles", HttpStatusCode.Forbidden, input with { ProviderId = 4 });
        await storage.SendAsync(HttpMethod.Post, "storage-profiles", HttpStatusCode.Forbidden, input with { ProviderId = 1 });
        await storage.SendAsync(HttpMethod.Post, "storage-profiles", HttpStatusCode.BadRequest,
            input with { CropId = crops.Inactive, ProfileCode = "INACTIVE" });
        await storage.SendAsync(HttpMethod.Post, "storage-profiles", HttpStatusCode.BadRequest,
            input with { CropId = long.MaxValue, ProfileCode = "MISSING" });
        await api.InspectAsync(async db =>
        {
            var original = await db.StorageProfiles.SingleAsync(p => p.Id == Id(first.Body, "profileId"));
            Assert.Equal(1, original.Revision);
            Assert.Equal(1L, original.CropId);
            Assert.Equal("VentilatedCrates", original.FactoryKind);
            Assert.Equal(2, await db.StorageProfiles.CountAsync(p => p.ProfileCode == "CROP-APPROVAL"));
            return true;
        });
        var filtered = await coordinator.SendAsync(HttpMethod.Get, $"storage-profiles?cropId={crops.Approved}", HttpStatusCode.OK);
        Assert.Equal(new[] { Id(second.Body, "profileId") }, Ids(filtered, "profileId"));
    }

    [Fact]
    public async Task Trip_coordinator_comes_from_trusted_configuration_and_cannot_be_supplied_in_the_body()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        using var transport = await api.BrowserAsync("transport");
        var input = TripInput(api);
        var first = await transport.SendAsync(HttpMethod.Post, "trips", HttpStatusCode.Created, input);
        Assert.Equal(api.UserId("coordinator"), first.Body.GetProperty("coordinatorId").GetInt32());
        var forged = JsonSerializer.SerializeToElement(input, ApiJson.Options).EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value.Clone());
        forged.Add("coordinatorId", JsonSerializer.SerializeToElement(api.UserId("other-coordinator")));
        await transport.SendAsync(HttpMethod.Post, "trips", HttpStatusCode.BadRequest, forged);

        api.Services.GetRequiredService<IConfiguration>()["Logistics:CoordinatorByProvider:1"] = null;
        var missing = await transport.SendAsync(HttpMethod.Post, "trips", HttpStatusCode.Conflict, input);
        Assert.Equal("coordinator_assignment", missing.Text("code"));
        api.Services.GetRequiredService<IConfiguration>()["Logistics:CoordinatorByProvider:1"] =
            api.UserId("transport").ToString(CultureInfo.InvariantCulture);
        var wrongRole = await transport.SendAsync(HttpMethod.Post, "trips", HttpStatusCode.Conflict, input);
        Assert.Equal("coordinator_assignment", wrongRole.Text("code"));
        Assert.Equal(2, await api.InspectAsync(db => db.Trips.CountAsync()));
    }

    [Fact]
    public async Task Trip_publication_and_editing_reject_foreign_drivers_and_vehicle_overloading()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        using var transport = await api.BrowserAsync("transport");
        var input = TripInput(api);
        await transport.SendAsync(HttpMethod.Post, "trips", HttpStatusCode.BadRequest,
            input with { DriverId = api.UserId("other-driver") });
        var current = await transport.SendAsync(HttpMethod.Get, $"trips/{api.TripId}", HttpStatusCode.OK);
        await transport.SendAsync(HttpMethod.Patch, $"trips/{api.TripId}", HttpStatusCode.BadRequest,
            input with { DriverId = api.UserId("other-driver") }, current.RequiredTag);
        await transport.SendAsync(HttpMethod.Post, "trips", HttpStatusCode.BadRequest, input with { MaxGrossG = 1000001 });
        await transport.SendAsync(HttpMethod.Post, "trips", HttpStatusCode.BadRequest, input with { MaxCrates = 51 });
        Assert.Equal(1, await api.InspectAsync(db => db.Trips.CountAsync()));
        Assert.Equal(api.UserId("driver"), await api.InspectAsync(db => db.Trips.Select(t => t.DriverId).SingleAsync()));
    }

    [Fact]
    public async Task Booked_trip_and_day_limits_cannot_shrink_below_use_and_edits_require_current_versions()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        await LogisticsWorkflowTests.ConfirmAsync(api);
        using var transport = await api.BrowserAsync("transport");
        using var storage = await api.BrowserAsync("storage");
        var current = await transport.SendAsync(HttpMethod.Get, $"trips/{api.TripId}", HttpStatusCode.OK);
        var input = TripInput(api);
        await transport.SendAsync(HttpMethod.Patch, $"trips/{api.TripId}", (HttpStatusCode)428, input);
        foreach (var below in new[]
        {
            input with { MaxGrossG = 879999 }, input with { MaxCrates = 39 }, input with { FareBudgetBdt = 3999.99m }
        })
        {
            var rejected = await transport.SendAsync(HttpMethod.Patch, $"trips/{api.TripId}", HttpStatusCode.Conflict,
                below, current.RequiredTag);
            Assert.Equal("trip_capacity", rejected.Text("code"));
        }
        var moved = await transport.SendAsync(HttpMethod.Patch, $"trips/{api.TripId}", HttpStatusCode.Conflict,
            input with { Destination = "Another market" }, current.RequiredTag);
        Assert.Equal("booked_trip", moved.Text("code"));
        var revised = input with { MaxGrossG = 900000, MaxCrates = 45, FareBudgetBdt = 5000m };
        var edited = await transport.SendAsync(HttpMethod.Patch, $"trips/{api.TripId}", HttpStatusCode.OK,
            revised, current.RequiredTag);
        Assert.Equal("20000", edited.Text("freeGrossG"));
        Assert.Equal(5, edited.Body.GetProperty("freeCrates").GetInt32());
        Assert.NotEqual(current.RequiredTag, edited.RequiredTag);
        await transport.SendAsync(HttpMethod.Patch, $"trips/{api.TripId}", HttpStatusCode.PreconditionFailed,
            input, current.RequiredTag);

        var dayTag = await DayTagAsync(storage, api.BayId, api.DayId);
        foreach (var below in new[] { new BayDayInput(api.ProfileId, 329999, 15), new BayDayInput(api.ProfileId, 330000, 14) })
        {
            var rejected = await storage.SendAsync(HttpMethod.Put, DayPath(api.BayId, api.Today), HttpStatusCode.Conflict,
                below, dayTag);
            Assert.Equal("storage_capacity", rejected.Text("code"));
        }
        var capacity = new BayDayInput(api.ProfileId, 400000, 20);
        var changed = await storage.SendAsync(HttpMethod.Put, DayPath(api.BayId, api.Today), HttpStatusCode.OK, capacity, dayTag);
        Assert.Equal("70000", changed.Text("freeGrossG"));
        Assert.Equal(5, changed.Body.GetProperty("freeCrates").GetInt32());
        await storage.SendAsync(HttpMethod.Put, DayPath(api.BayId, api.Today), HttpStatusCode.PreconditionFailed, capacity, dayTag);
    }

    [Fact]
    public async Task Bay_day_creation_and_replacement_require_distinct_preconditions_and_an_owned_profile()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        using var storage = await api.BrowserAsync("storage");
        using var otherStorage = await api.BrowserAsync("other-storage");
        var date = api.Today.AddDays(1);
        var path = DayPath(api.BayId, date);
        var input = new BayDayInput(api.ProfileId, 500000, 25);
        var missing = await storage.SendAsync(HttpMethod.Put, path, (HttpStatusCode)428, input);
        Assert.Equal("precondition_required", missing.Text("code"));
        var created = await storage.SendAsync(HttpMethod.Put, path, HttpStatusCode.Created, input, createOnly: true);
        await storage.SendAsync(HttpMethod.Put, path, HttpStatusCode.PreconditionFailed, input, createOnly: true);
        await storage.SendAsync(HttpMethod.Put, path, (HttpStatusCode)428, input);
        var edited = await storage.SendAsync(HttpMethod.Put, path, HttpStatusCode.OK,
            input with { MaxCrates = 26 }, created.RequiredTag);
        Assert.NotEqual(created.RequiredTag, edited.RequiredTag);
        await storage.SendAsync(HttpMethod.Put, path, HttpStatusCode.PreconditionFailed, input, created.RequiredTag);
        var foreign = await otherStorage.SendAsync(HttpMethod.Post, "storage-profiles", HttpStatusCode.Created,
            new StorageProfileInput(4, 1, "FOREIGN-CROP", "VentilatedCrates"));
        await storage.SendAsync(HttpMethod.Put, DayPath(api.BayId, date.AddDays(1)), HttpStatusCode.BadRequest,
            input with { ProfileId = Id(foreign.Body, "profileId") }, createOnly: true);
        Assert.Equal(2, await api.InspectAsync(db => db.BayDays.CountAsync()));
    }

    [Fact]
    public async Task A_released_historical_booking_still_freezes_its_day_profile()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        var shipment = await LogisticsWorkflowTests.ConfirmAsync(api);
        using var storage = await api.BrowserAsync("storage");
        using var coordinator = await api.BrowserAsync("coordinator");
        var replacement = await storage.SendAsync(HttpMethod.Post, "storage-profiles", HttpStatusCode.Created,
            new StorageProfileInput(3, 1, "TOMATO-CRATES", "CoveredDry", 1));
        var plan = await coordinator.SendAsync(HttpMethod.Get, $"plans/{shipment.PlanId}", HttpStatusCode.OK);
        await coordinator.SendAsync(HttpMethod.Post, $"plans/{shipment.PlanId}/cancel", HttpStatusCode.OK,
            new { reason = "Cancel before collection so the booked storage becomes history." }, plan.RequiredTag);
        await api.InspectAsync(async db =>
        {
            var history = await db.StorageReservations.ToArrayAsync();
            Assert.Equal(2, history.Length);
            Assert.All(history, row => Assert.Equal("Released", row.State));
            Assert.Equal(0L, await db.BayDays.Where(d => d.Id == api.DayId).Select(d => d.UsedGrossG).SingleAsync());
            return true;
        });
        var tag = await DayTagAsync(storage, api.BayId, api.DayId);
        var denied = await storage.SendAsync(HttpMethod.Put, DayPath(api.BayId, api.Today), HttpStatusCode.Conflict,
            new BayDayInput(Id(replacement.Body, "profileId"), 330000, 15), tag);
        Assert.Equal("profile_frozen", denied.Text("code"));
        var reduced = await storage.SendAsync(HttpMethod.Put, DayPath(api.BayId, api.Today), HttpStatusCode.OK,
            new BayDayInput(api.ProfileId, 100000, 5), tag);
        Assert.Equal(api.ProfileId, Id(reduced.Body, "profileId"));
    }

    [Fact]
    public async Task Storage_search_requires_every_night_the_requested_profile_and_both_capacity_dimensions()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        var expected = await api.InspectAsync(async db =>
        {
            var alternate = new StorageProfile
            {
                ProviderId = 3,
                CropId = 1,
                ProfileCode = "ALTERNATE",
                FactoryKind = "CoveredDry",
                Revision = 1
            };
            db.StorageProfiles.Add(alternate);
            var bays = new[] { "ALL-NIGHTS", "SHORT-GRAMS", "SHORT-CRATES", "WRONG-PROFILE", "CLOSED" }
                .Select(code => new StorageBay { ProviderId = 3, Code = code, Location = "Fixture depot", IsActive = code != "CLOSED" })
                .ToArray();
            db.StorageBays.AddRange(bays);
            await db.SaveChangesAsync();
            foreach (var bay in bays)
                for (var offset = 0; offset < 2; offset++)
                    db.BayDays.Add(new BayDay
                    {
                        BayId = bay.Id,
                        LocalDate = api.Today.AddDays(offset),
                        MaxGrossG = 1000,
                        MaxCrates = 10,
                        UsedGrossG = bay.Code == "SHORT-GRAMS" && offset == 1 ? 950 : 0,
                        UsedCrates = bay.Code == "SHORT-CRATES" && offset == 0 ? 9 : 0,
                        ProfileId = bay.Code == "WRONG-PROFILE" && offset == 1 ? alternate.Id : api.ProfileId
                    });
            await db.SaveChangesAsync();
            return bays[0].Id;
        });
        using var coordinator = await api.BrowserAsync("coordinator");
        var path = $"storage-bays?from={Date(api.Today)}&until={Date(api.Today.AddDays(2))}&profileId={api.ProfileId}&grossG=100&crates=2";
        var result = await coordinator.SendAsync(HttpMethod.Get, path, HttpStatusCode.OK);
        Assert.Equal(new[] { expected }, Ids(result, "bayId"));
        var bay = Assert.Single(result.Body.GetProperty("items").EnumerateArray());
        Assert.Equal(2, bay.GetProperty("days").GetArrayLength());
        Assert.All(bay.GetProperty("days").EnumerateArray(), day =>
        {
            Assert.True(Id(day, "freeGrossG") >= 100);
            Assert.True(day.GetProperty("freeCrates").GetInt32() >= 2);
            Assert.Equal(api.ProfileId, Id(day, "profileId"));
        });
        Assert.DoesNotContain(api.BayId, Ids(result, "bayId"));
        await coordinator.SendAsync(HttpMethod.Get, $"storage-bays?from={Date(api.Today)}", HttpStatusCode.BadRequest);
        await coordinator.SendAsync(HttpMethod.Get,
            $"storage-bays?from={Date(api.Today)}&until={Date(api.Today)}", HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Vehicle_cursor_pages_return_fifty_then_one_without_foreign_rows_or_duplicates()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        var all = await api.InspectAsync(async db =>
        {
            for (var index = 0; index < 50; index++)
                db.Vehicles.Add(new Vehicle { ProviderId = 1, Registration = $"PAGE-{index:D2}", RatedGrossG = 1000, RatedCrates = 2 });
            db.Vehicles.Add(new Vehicle { ProviderId = 2, Registration = "FOREIGN-PAGE", RatedGrossG = 1000, RatedCrates = 2 });
            await db.SaveChangesAsync();
            return await db.Vehicles.Where(v => v.ProviderId == 1).OrderBy(v => v.Id).Select(v => v.Id).ToArrayAsync();
        });
        using var transport = await api.BrowserAsync("transport");
        var first = await transport.SendAsync(HttpMethod.Get, "vehicles", HttpStatusCode.OK);
        var firstIds = Ids(first, "vehicleId");
        Assert.Equal(50, firstIds.Length);
        Assert.Equal(all.Take(50), firstIds);
        var cursor = first.Text("nextCursor");
        Assert.False(string.IsNullOrWhiteSpace(cursor));
        var second = await transport.SendAsync(HttpMethod.Get, "vehicles?cursor=" + Uri.EscapeDataString(cursor), HttpStatusCode.OK);
        Assert.Equal(all.Skip(50), Ids(second, "vehicleId"));
        Assert.Single(Ids(second, "vehicleId"));
        Assert.Equal(JsonValueKind.Null, second.Body.GetProperty("nextCursor").ValueKind);
        Assert.Equal(51, firstIds.Concat(Ids(second, "vehicleId")).Distinct().Count());
        await transport.SendAsync(HttpMethod.Get, "vehicles?cursor=broken", HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Reassigning_a_dispatched_trip_closes_consent_and_requires_the_new_drivers_own_session()
    {
        await using var api = new LogisticsApi();
        await api.InitializeAsync();
        await api.InspectAsync(async db =>
        {
            var trip = await db.Trips.SingleAsync(t => t.Id == api.TripId);
            trip.Status = "Dispatched";
            trip.DispatchedAtUtc = Now();
            db.ProviderStaff.Add(new ProviderStaff { ProviderId = 1, UserId = api.UserId("other-driver") });
            return await db.SaveChangesAsync();
        });
        using var transport = await api.BrowserAsync("transport");
        using var driver = await api.BrowserAsync("driver");
        using var replacement = await api.BrowserAsync("other-driver");
        using var coordinator = await api.BrowserAsync("coordinator");
        var session = await driver.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/tracking-sessions", HttpStatusCode.Created, new { });
        object Fix() => new { sampleId = Guid.NewGuid(), capturedAtUtc = Now(), latitude = 23.81, longitude = 90.41, accuracyM = 5.0 };
        await driver.SendAsync(HttpMethod.Post, $"tracking-sessions/{session.Text("sessionId")}/fixes", HttpStatusCode.Created, Fix());
        var visible = await coordinator.SendAsync(HttpMethod.Get, $"trips/{api.TripId}/latest-position", HttpStatusCode.OK);
        Assert.True(visible.Body.GetProperty("available").GetBoolean());
        var current = await transport.SendAsync(HttpMethod.Get, $"trips/{api.TripId}", HttpStatusCode.OK);
        var input = TripInput(api) with { DriverId = api.UserId("other-driver") };
        await transport.SendAsync(HttpMethod.Patch, $"trips/{api.TripId}", HttpStatusCode.Conflict,
            input with { Destination = "Changed after dispatch" }, current.RequiredTag);
        var changed = await transport.SendAsync(HttpMethod.Patch, $"trips/{api.TripId}", HttpStatusCode.OK, input, current.RequiredTag);
        Assert.Equal("Dispatched", changed.Text("status"));
        Assert.Equal(2, changed.Body.GetProperty("driverAssignmentRevision").GetInt32());
        Assert.Equal(api.UserId("other-driver"), changed.Body.GetProperty("driverId").GetInt32());
        await api.InspectAsync(async db =>
        {
            var saved = await db.TrackingSessions.SingleAsync();
            Assert.NotNull(saved.EndedAtUtc);
            Assert.Equal("DriverReassigned", saved.EndReason);
            return true;
        });
        var hidden = await coordinator.SendAsync(HttpMethod.Get, $"trips/{api.TripId}/latest-position", HttpStatusCode.OK);
        Assert.False(hidden.Body.GetProperty("available").GetBoolean());
        Assert.False(hidden.Body.TryGetProperty("latitude", out _));
        await driver.SendAsync(HttpMethod.Post, $"tracking-sessions/{session.Text("sessionId")}/fixes", HttpStatusCode.Forbidden, Fix());
        var next = await replacement.SendAsync(HttpMethod.Post, $"trips/{api.TripId}/tracking-sessions", HttpStatusCode.Created, new { });
        Assert.NotEqual(session.Text("sessionId"), next.Text("sessionId"));
        Assert.Equal(1, await api.InspectAsync(db => db.TrackingSessions.CountAsync(s => s.EndedAtUtc == null)));
        var awaitingNewFix = await coordinator.SendAsync(HttpMethod.Get, $"trips/{api.TripId}/latest-position", HttpStatusCode.OK);
        Assert.False(awaitingNewFix.Body.GetProperty("available").GetBoolean());
    }

    private static TripInput TripInput(LogisticsApi api) => new(api.VehicleId, "Dhaka market",
        api.PickupFromUtc, api.PickupToUtc, api.DeliverFromUtc, api.DeliverToUtc,
        1000000, 50, 4000m, api.UserId("driver"));

    private static long Id(JsonElement value, string field) =>
        long.Parse(value.GetProperty(field).GetString()!, CultureInfo.InvariantCulture);

    private static long[] Ids(LogisticsReply reply, string field) =>
        reply.Body.GetProperty("items").EnumerateArray().Select(item => Id(item, field)).ToArray();

    private static int[] DriverIds(LogisticsReply reply) =>
        reply.Body.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetInt32()).ToArray();

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string DayPath(long bayId, DateOnly date) => $"storage-bays/{bayId}/days/{Date(date)}";

    private static async Task<string> DayTagAsync(LogisticsBrowser browser, long bayId, long dayId)
    {
        var result = await browser.SendAsync(HttpMethod.Get, "storage-bays", HttpStatusCode.OK);
        return result.Body.GetProperty("items").EnumerateArray().Single(bay => Id(bay, "bayId") == bayId)
            .GetProperty("days").EnumerateArray().Single(day => Id(day, "bayDayId") == dayId).GetProperty("etag").GetString()!;
    }

    private static DateTime Now()
    {
        var utc = DateTime.UtcNow;
        return new DateTime(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    }
}