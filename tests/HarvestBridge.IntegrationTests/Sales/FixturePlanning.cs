using HarvestBridge.BLL.Services.Sales.Planning;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace HarvestBridge.IntegrationTests.Sales;

// Sales uses the production Marketplace ports. Substitute Logistics and, in Sales-only tests, Settlement.
// All mutable fixture data shares the sales command's real database transaction.
internal sealed partial class FixtureModules : ISalesLogistics
{
    internal static readonly DateTime Pickup = new(2030, 11, 29, 4, 0, 0, DateTimeKind.Utc);
    internal static readonly DateTime Delivery = new(2030, 12, 1, 6, 0, 0, DateTimeKind.Utc);
    internal const string Destination = "Dhaka wholesale market";
    internal const long FirstContentionFare = 2001;
    internal const long ContentionTrip = 22;
    internal const int ContentionCount = 50;

    internal static async Task Seed(HarvestBridgeDbContext db, IReadOnlyDictionary<string, int> users)
    {
        // Keep the published Appendix A identifiers for both the HTTP tests and the Postman collection.
        await using var transaction = await db.Database.BeginTransactionAsync();
        Lot Source(long id, string owner, long grams, string term, decimal? percent = null) => new()
        {
            Id = id, CooperativeId = Cooperative.PilotId, FarmerId = users[owner], CropId = 1, GradeId = 2,
            AvailableG = grams, PricePerKg = 100m, PaymentTerm = term, AdvancePercent = percent,
            PickupPoint = "Cooperative collection", PickupStartUtc = Pickup, PickupEndUtc = Pickup.AddHours(2),
            PublishedAtUtc = Pickup.AddDays(-2)
        };
        await InsertWithIds(db, Source(11, "farm-1", 400_000, "CashOnDelivery"),
            Source(12, "farm-2", 300_000, "ProduceAdvance", 30m),
            Source(13, "farm-3", 200_000, "FreightOnlyAdvance"));

        var first = Request(users["buyer-a"], 500_000);
        first.Id = AppendixA.FirstRequest;
        var second = Request(users["buyer-b"], 300_000);
        second.Id = AppendixA.SecondRequest;
        second.StorageFrom = new DateOnly(2030, 11, 30);
        second.StorageUntil = new DateOnly(2030, 12, 1);
        await InsertWithIds(db, first, second);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE FixtureResources (
                Id bigint PRIMARY KEY, Grams bigint NOT NULL, Crates int NOT NULL, OwnerId int NOT NULL,
                Revision int NOT NULL DEFAULT 1, State varchar(24) NOT NULL, Fare decimal(19,2) NOT NULL);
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
            (21,1_000_000,50,users["coordinator"],"Open"),
            (70,330_000,15,users["storage"],"Open"), (71,330_000,15,users["storage"],"Open"),
            (52,0,0,users["transport"],"Approved"), (53,0,0,users["transport"],"Approved")
        })
        {
            var (id, grams, crates, owner, state) = row;
            var fare = id == 21 ? 4_000m : 0m;
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO FixtureResources (Id,Grams,Crates,OwnerId,State,Fare)
                VALUES ({id},{grams},{crates},{owner},{state},{fare})
                """);
        }
        await transaction.CommitAsync();
    }

    internal static BuyerRequest Request(int buyerId, long grams) => new()
    {
        CooperativeId = Cooperative.PilotId, BuyerId = buyerId, CropId = 1, GradeId = 2,
        RequestedG = grams, Destination = Destination, DeliveryStartUtc = Delivery,
        DeliveryEndUtc = Delivery.AddHours(2), SubmittedAtUtc = Pickup.AddDays(-1)
    };

    private static async Task InsertWithIds<T>(HarvestBridgeDbContext db, params T[] rows) where T : class
    {
        // The SQL Server harness maps every table into its own generated schema.
        Task IdentityInsert(bool enable)
        {
            if (db is not SalesTestDbContext sql) return Task.CompletedTask;
            var table = db.Model.FindEntityType(typeof(T))!.GetTableName()!;
            var name = db.GetService<ISqlGenerationHelper>().DelimitIdentifier(table, sql.TestSchema);
            var statement = $"SET IDENTITY_INSERT {name} {(enable ? "ON" : "OFF")}";
            return db.Database.ExecuteSqlRawAsync(statement);
        }
        await IdentityInsert(true);
        try
        {
            db.Set<T>().AddRange(rows);
            await db.SaveChangesAsync();
        }
        finally
        {
            await IdentityInsert(false);
        }
    }

    public sealed class Resource
    {
        public long Id { get; set; }
        public long Grams { get; set; }
        public int Crates { get; set; }
        public int OwnerId { get; set; }
        public int Revision { get; set; }
        public string State { get; set; } = "";
        public decimal Fare { get; set; }
    }

    internal static Task<Resource?> ResourceAsync(HarvestBridgeDbContext db, long id, CancellationToken ct = default) =>
        db.Database.SqlQuery<Resource>($"SELECT * FROM FixtureResources WHERE Id = {id}").SingleOrDefaultAsync(ct);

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
