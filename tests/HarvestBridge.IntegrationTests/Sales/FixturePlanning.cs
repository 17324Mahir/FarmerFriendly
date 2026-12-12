using HarvestBridge.Api.Modules.Sales;
using HarvestBridge.Api.Modules.Sales.Planning;
using HarvestBridge.Api.Platform.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Sales;

// Only the unmerged Marketplace/Logistics/Settlement ports are substituted.
// All mutable fixture data shares the sales command's real database transaction.
internal sealed partial class FixtureModules : ISalesMarketplace, ISalesLogistics
{
    internal static readonly DateTime Pickup = new(2030, 11, 29, 4, 0, 0, DateTimeKind.Utc);
    internal static readonly DateTime Delivery = new(2030, 12, 1, 6, 0, 0, DateTimeKind.Utc);
    internal const string Destination = "Dhaka wholesale market";
    internal const long FirstContentionRequest = 1001;
    internal const long FirstContentionFare = 2001;
    internal const long ContentionTrip = 22;
    internal const int ContentionCount = 50;
    internal static byte[] Version(int revision) => BitConverter.GetBytes((long)revision);

    internal static async Task Seed(HarvestBridgeDbContext db, IReadOnlyDictionary<string, int> users)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE FixtureResources (
                Id bigint PRIMARY KEY, Grams bigint NOT NULL, Crates int NOT NULL, OwnerId int NOT NULL,
                AssignedTo int NULL, Revision int NOT NULL, State varchar(24) NOT NULL, Fare decimal(19,2) NOT NULL, StorageNights int NOT NULL DEFAULT 0);
            CREATE TABLE FixtureBookings (
                LineId bigint PRIMARY KEY, LotId bigint NOT NULL, OrderId bigint NOT NULL, NetG bigint NOT NULL,
                GrossG bigint NOT NULL, Crates int NOT NULL, Freight decimal(19,2) NOT NULL,
                State varchar(24) NOT NULL, DispatchedG bigint NULL);
            CREATE TABLE FixtureStorageBookings (
                LineId bigint NOT NULL, DayId bigint NOT NULL, GrossG bigint NOT NULL, Crates int NOT NULL,
                PRIMARY KEY (LineId,DayId));
            CREATE TABLE FixtureCancellations (OrderId bigint PRIMARY KEY);
            """);
        foreach (var row in new[]
        {
            (11,400_000,0,users["farm-1"],"Published"), (12,300_000,0,users["farm-2"],"Published"),
            (13,200_000,0,users["farm-3"],"Published"), (21,1_000_000,50,users["coordinator"],"Open"),
            (70,330_000,15,users["storage"],"Open"), (71,330_000,15,users["storage"],"Open"), (101,500_000,0,users["buyer-a"],"Open"),
            (102,300_000,0,users["buyer-b"],"Open"),
            (52,0,0,users["transport"],"Approved"), (53,0,0,users["transport"],"Approved")
        })
        {
            var (id, grams, crates, owner, state) = row;
            var fare = id == 21 ? 4_000m : 0m;
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO FixtureResources (Id,Grams,Crates,OwnerId,AssignedTo,Revision,State,Fare,StorageNights)
                VALUES ({id},{grams},{crates},{owner},NULL,1,{state},{fare},{(id == 102 ? 1 : 0)})
                """);
        }
    }

    public sealed class Resource
    {
        public long Id { get; set; }
        public long Grams { get; set; }
        public int Crates { get; set; }
        public int OwnerId { get; set; }
        public int? AssignedTo { get; set; }
        public int Revision { get; set; }
        public string State { get; set; } = "";
        public decimal Fare { get; set; }
        public int StorageNights { get; set; }
    }

    internal static Task<Resource?> ResourceAsync(HarvestBridgeDbContext db, long id, CancellationToken ct = default) =>
        db.Database.SqlQuery<Resource>($"SELECT * FROM FixtureResources WHERE Id = {id}").SingleOrDefaultAsync(ct);

    public async Task<RequestFacts?> RequestAsync(SalesScope scope, long id, CancellationToken ct)
    {
        if (id is not (101 or 102) && (id < FirstContentionRequest || id >= FirstContentionRequest + ContentionCount))
            return null;
        var row = await ResourceAsync(scope.Db, id, ct);
        if (row is null) return null;
        return new(id, 1, row.OwnerId, row.AssignedTo, 1, 2, row.Grams, Destination,
            Delivery, Delivery.AddHours(2), row.StorageNights > 0 ? new DateOnly(2030, 12, 1).AddDays(-row.StorageNights) : null,
            row.StorageNights > 0 ? new DateOnly(2030, 12, 1) : null, row.State, row.Revision, Version(row.Revision));
    }

    public async Task<RequestFacts> ClaimAsync(SalesScope scope, long id, int cooperativeId, int coordinatorId,
        byte[] expectedVersion, CancellationToken ct)
    {
        Assert.Equal(1, cooperativeId);
        var revision = BitConverter.ToInt64(expectedVersion);
        var changed = await scope.Db.Database.ExecuteSqlAsync($"""
            UPDATE FixtureResources SET AssignedTo={coordinatorId}, Revision=Revision+1
            WHERE Id={id} AND State='Open' AND AssignedTo IS NULL AND Revision={revision}
            """, ct);
        Assert.Equal(1, changed);
        return (await RequestAsync(scope, id, ct))!;
    }

    public async Task<LotFacts?> LotAsync(SalesScope scope, long id, CancellationToken ct)
    {
        if (id is < 11 or > 13) return null;
        var row = await ResourceAsync(scope.Db, id, ct);
        if (row is null) return null;
        var term = id switch { 11 => "CashOnDelivery", 12 => "ProduceAdvance", _ => "FreightOnlyAdvance" };
        return new(id, 1, row.OwnerId, $"Farm {id - 10}", 1, 2, row.Grams, 100m, term,
            id == 12 ? 30m : null, "Cooperative collection", Pickup, Pickup.AddHours(2), row.State, row.Revision);
    }

    public async Task<TripFacts?> TripAsync(SalesScope scope, long id, CancellationToken ct)
    {
        if (id is not (AppendixA.Trip or ContentionTrip)) return null;
        var row = await ResourceAsync(scope.Db, id, ct);
        return row is null ? null : new(id, 1, row.OwnerId, Destination, Pickup, Pickup.AddHours(2),
            Delivery, Delivery.AddHours(2), row.Grams, row.Crates, row.Fare, row.State);
    }

    public async Task<FareFacts?> LatestFareAsync(SalesScope scope, long planId, long tripId, CancellationToken ct)
    {
        if (tripId == AppendixA.Trip)
            return new(AppendixA.Fare + planId - 1, planId, tripId, 4_000m);
        if (tripId != ContentionTrip) return null;
        var fare = await ResourceAsync(scope.Db, FirstContentionFare + planId - 1, ct);
        return fare is { State: "Approved" } ? new(fare.Id, planId, tripId, fare.Fare) : null;
    }

    public async Task<BayDayFacts?> BayDayAsync(SalesScope scope, long id, LotFacts lot, CancellationToken ct)
    {
        if (id is not (70 or 71)) return null;
        var row = await ResourceAsync(scope.Db, id, ct);
        return row is null ? null : new(id, 1, 70, new DateOnly(2030, 11, id == 70 ? 29 : 30), 60, 1, row.Grams, row.Crates, true);
    }
}
