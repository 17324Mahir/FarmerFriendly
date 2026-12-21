using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Logistics;

public sealed class LogisticsModelTests
{
    [Theory]
    [InlineData("vehicle")]
    [InlineData("bay")]
    [InlineData("profile")]
    public async Task Provider_kind_is_enforced_even_for_a_direct_database_write(string resource)
    {
        await using var fixture = await ModelDatabase.OpenAsync();
        var db = fixture.Db;

        if (resource == "vehicle")
            db.Vehicles.Add(new Vehicle { ProviderId = 3, Registration = "WRONG-KIND", RatedGrossG = 1000000, RatedCrates = 50 });
        else if (resource == "bay")
            db.StorageBays.Add(new StorageBay { ProviderId = 1, Code = "WRONG-KIND", Location = "Test warehouse" });
        else
            db.StorageProfiles.Add(new StorageProfile
            {
                ProviderId = 1,
                CropId = 1,
                ProfileCode = "WRONG-KIND",
                Revision = 1,
                FactoryKind = "VentilatedCrates"
            });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("FOREIGN KEY", Assert.IsType<SqliteException>(error.InnerException).Message);
    }

    [Theory]
    [InlineData(1000001L, 10, 0)]
    [InlineData(100000L, 51, 0)]
    [InlineData(-1L, 10, 0)]
    [InlineData(100000L, 10, 4001)]
    public async Task A_trip_cannot_store_oversubscribed_or_negative_counters(long grams, int crates, int fare)
    {
        await using var fixture = await ModelDatabase.OpenAsync();
        var trip = fixture.NewTrip();
        trip.UsedGrossG = grams;
        trip.UsedCrates = crates;
        trip.CommittedFareBdt = fare;
        fixture.Db.Trips.Add(trip);

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => fixture.Db.SaveChangesAsync());
        Assert.Contains("CHECK constraint", Assert.IsType<SqliteException>(error.InnerException).Message);
    }

    [Fact]
    public async Task Stale_capacity_updates_cannot_overwrite_a_newer_booking()
    {
        await using var fixture = await ModelDatabase.OpenAsync();
        fixture.Db.Trips.Add(fixture.NewTrip());
        await fixture.Db.SaveChangesAsync();

        await using var first = fixture.NewContext();
        await using var second = fixture.NewContext();
        var a = await first.Trips.SingleAsync();
        var b = await second.Trips.SingleAsync();

        a.UsedGrossG = 330000;
        a.UsedCrates = 15;
        b.UsedGrossG = 220000;
        b.UsedCrates = 10;

        await first.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());

        var stored = await fixture.Db.Trips.AsNoTracking().SingleAsync();
        Assert.Equal(330000L, stored.UsedGrossG);
        Assert.Equal(15, stored.UsedCrates);
    }

    [Fact]
    public async Task One_open_tracking_session_is_allowed_but_stopped_history_is_retained()
    {
        await using var fixture = await ModelDatabase.OpenAsync();
        var trip = fixture.NewTrip();
        fixture.Db.Trips.Add(trip);
        await fixture.Db.SaveChangesAsync();

        var first = new TrackingSession
        {
            TripId = trip.Id,
            DriverId = 102,
            DriverAssignmentRevision = 1,
            StartedAtUtc = At(10)
        };
        fixture.Db.TrackingSessions.Add(first);
        await fixture.Db.SaveChangesAsync();

        var duplicate = new TrackingSession
        {
            TripId = trip.Id,
            DriverId = 102,
            DriverAssignmentRevision = 1,
            StartedAtUtc = At(11)
        };
        fixture.Db.TrackingSessions.Add(duplicate);
        await Assert.ThrowsAsync<DbUpdateException>(() => fixture.Db.SaveChangesAsync());
        fixture.Db.Entry(duplicate).State = EntityState.Detached;

        first.EndedAtUtc = At(11);
        first.EndReason = "DriverStopped";
        await fixture.Db.SaveChangesAsync();

        duplicate.Id = 0;
        fixture.Db.TrackingSessions.Add(duplicate);
        await fixture.Db.SaveChangesAsync();

        Assert.Equal(2, await fixture.Db.TrackingSessions.CountAsync());
        Assert.Equal(1, await fixture.Db.TrackingSessions.CountAsync(s => s.EndedAtUtc == null));
    }

    [Fact]
    public async Task A_published_bay_day_has_one_identity_per_bay_and_local_date()
    {
        await using var fixture = await ModelDatabase.OpenAsync();

        var profile = new StorageProfile
        {
            ProviderId = 3,
            CropId = 1,
            ProfileCode = "Tomatoes",
            FactoryKind = "VentilatedCrates",
            Revision = 1
        };
        var bay = new StorageBay { ProviderId = 3, Code = "A", Location = "Test storage" };

        fixture.Db.AddRange(profile, bay);
        await fixture.Db.SaveChangesAsync();

        fixture.Db.BayDays.Add(new BayDay
        {
            BayId = bay.Id,
            ProfileId = profile.Id,
            LocalDate = new DateOnly(2030, 1, 10),
            MaxGrossG = 400000,
            MaxCrates = 20
        });
        await fixture.Db.SaveChangesAsync();

        fixture.Db.BayDays.Add(new BayDay
        {
            BayId = bay.Id,
            ProfileId = profile.Id,
            LocalDate = new DateOnly(2030, 1, 10),
            MaxGrossG = 900000,
            MaxCrates = 60
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => fixture.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task Logistics_locks_require_the_callers_transaction_and_context()
    {
        await using var fixture = await ModelDatabase.OpenAsync();
        var repository = new LogisticsRepository(fixture.Db);

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.LockTripAsync(1, CancellationToken.None));

        await using var transaction = await fixture.Db.Database.BeginTransactionAsync();
        await using var other = fixture.NewContext();

        Assert.Throws<InvalidOperationException>(() => repository.RequireScope(other));
        repository.RequireScope(fixture.Db);
        Assert.Null(await repository.LockTripAsync(9999, CancellationToken.None));
    }

    [Fact]
    public void Sql_server_schema_has_precise_coordinates_and_preserves_related_history()
    {
        var options = new DbContextOptionsBuilder<HarvestBridgeDbContext>()
            .UseSqlServer("Server=localhost;Database=LogisticsModelOnly;Integrated Security=true").Options;

        using var db = new HarvestBridgeDbContext(options);
        var script = db.Database.GenerateCreateScript();

        Assert.Contains("CREATE TABLE [logistics].[Trips]", script);
        Assert.Contains("CREATE TABLE [tracking].[Samples]", script);
        Assert.Contains("decimal(9,6)", script);
        Assert.Contains("WHERE [EndedAtUtc] IS NULL", script);

        foreach (var entity in db.Model.GetEntityTypes().Where(e => e.GetSchema() is "logistics" or "tracking"))
            Assert.All(entity.GetForeignKeys(), key => Assert.Equal(DeleteBehavior.NoAction, key.DeleteBehavior));
    }

    private static DateTime At(int hour) => new(2030, 1, 10, hour, 0, 0, DateTimeKind.Utc);

    private sealed class ModelDatabase : IAsyncDisposable
    {
        private readonly SqliteConnection connection;
        private readonly DbContextOptions<HarvestBridgeDbContext> options;

        private ModelDatabase(SqliteConnection connection)
        {
            this.connection = connection;
            options = new DbContextOptionsBuilder<HarvestBridgeDbContext>().UseSqlite(connection).Options;
            Db = new HarvestBridgeDbContext(options);
        }

        internal HarvestBridgeDbContext Db { get; }

        internal HarvestBridgeDbContext NewContext() => new(options);

        internal static async Task<ModelDatabase> OpenAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
            await connection.OpenAsync();

            var fixture = new ModelDatabase(connection);
            await fixture.Db.Database.EnsureCreatedAsync();

            fixture.Db.Users.AddRange(User(101, "Coordinator"), User(102, "Driver"));
            fixture.Db.Vehicles.Add(new Vehicle
            {
                Id = 101,
                ProviderId = 1,
                Registration = "TEST-TRUCK",
                RatedGrossG = 1000000,
                RatedCrates = 50
            });

            await fixture.Db.SaveChangesAsync();
            return fixture;
        }

        internal Trip NewTrip() => new()
        {
            VehicleId = 101,
            CoordinatorId = 101,
            DriverId = 102,
            Destination = "Test destination",
            PickupFromUtc = At(8),
            PickupToUtc = At(10),
            DeliverFromUtc = At(12),
            DeliverToUtc = At(16),
            MaxGrossG = 1000000,
            MaxCrates = 50,
            FareBudgetBdt = 4000m
        };

        private static ApplicationUser User(int id, string label)
        {
            var email = label.ToLowerInvariant() + "@logistics-model.example.test";

            return new ApplicationUser
            {
                Id = id,
                DisplayName = label,
                Email = email,
                UserName = email,
                NormalizedEmail = email.ToUpperInvariant(),
                NormalizedUserName = email.ToUpperInvariant()
            };
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}