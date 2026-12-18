using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Marketplace
{
    public class MarketplaceModelTests
    {
        private static readonly DateTime StartUtc =
            new DateTime(2030, 1, 2, 4, 0, 0, DateTimeKind.Utc);

        [Fact]
        public async Task Preferred_lot_link_survives_withdrawal_without_changing_stock()
        {
            await using var connection = new SqliteConnection(
                "Data Source=:memory:;Foreign Keys=True");

            await connection.OpenAsync();

            await using var db = CreateContext(connection);
            await InitializeAsync(db);

            var lot = CreateLot();

            db.Lots.Add(lot);
            await db.SaveChangesAsync();

            var request = CreateRequest();

            db.Requests.Add(request);
            await db.SaveChangesAsync();

            db.RequestLotRefs.Add(new RequestLotRef
            {
                RequestId = request.Id,
                LotId = lot.Id
            });

            await db.SaveChangesAsync();

            var availableAfterRequest = await db.Lots
                .AsNoTracking()
                .Where(l => l.Id == lot.Id)
                .Select(l => l.AvailableG)
                .SingleAsync();

            Assert.Equal(400000L, availableAfterRequest);

            lot.PublicationState = "Withdrawn";

            await db.SaveChangesAsync();

            db.ChangeTracker.Clear();

            var storedReference = await db.RequestLotRefs
                .Include(r => r.Lot)
                .SingleAsync();

            Assert.Equal(request.Id, storedReference.RequestId);
            Assert.Equal(lot.Id, storedReference.LotId);
            Assert.NotNull(storedReference.Lot);

            Assert.Equal(
                "Withdrawn",
                storedReference.Lot!.PublicationState);

            Assert.Equal(
                400000L,
                storedReference.Lot!.AvailableG);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Grade_from_another_crop_is_rejected(bool useRequest)
        {
            await using var connection = new SqliteConnection(
                "Data Source=:memory:;Foreign Keys=True");

            await connection.OpenAsync();

            await using var db = CreateContext(connection);
            await InitializeAsync(db);

            // Both helpers use crop 1001.
            // Grade 2002 belongs to crop 1002.
            if (useRequest)
            {
                var request = CreateRequest();
                request.GradeId = 2002;

                db.Requests.Add(request);
            }
            else
            {
                var lot = CreateLot();
                lot.GradeId = 2002;

                db.Lots.Add(lot);
            }

            var exception = await Assert.ThrowsAsync<DbUpdateException>(
                () => db.SaveChangesAsync());

            var sqliteException = Assert.IsType<SqliteException>(
                exception.InnerException);

            Assert.Contains("FOREIGN KEY", sqliteException.Message);
        }

        [Fact]
        public async Task Stale_lot_update_does_not_overwrite_newer_stock()
        {
            await using var connection = new SqliteConnection(
                "Data Source=:memory:;Foreign Keys=True");

            await connection.OpenAsync();

            await using var db = CreateContext(connection);
            await InitializeAsync(db);

            db.Lots.Add(CreateLot());
            await db.SaveChangesAsync();

            await using var firstDb = CreateContext(connection);
            await using var secondDb = CreateContext(connection);

            // Both contexts read the same original version.
            var firstLot = await firstDb.Lots.SingleAsync();
            var secondLot = await secondDb.Lots.SingleAsync();

            firstLot.AvailableG = 300000;
            secondLot.AvailableG = 250000;

            await firstDb.SaveChangesAsync();

            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
                () => secondDb.SaveChangesAsync());

            var storedLot = await db.Lots
                .AsNoTracking()
                .SingleAsync();

            Assert.Equal(300000L, storedLot.AvailableG);
        }

        [Fact]
        public async Task Stale_request_update_does_not_overwrite_newer_details()
        {
            await using var connection = new SqliteConnection(
                "Data Source=:memory:;Foreign Keys=True");

            await connection.OpenAsync();

            await using var db = CreateContext(connection);
            await InitializeAsync(db);

            db.Requests.Add(CreateRequest());
            await db.SaveChangesAsync();

            await using var firstDb = CreateContext(connection);
            await using var secondDb = CreateContext(connection);

            // Both contexts read the same original version.
            var firstRequest = await firstDb.Requests.SingleAsync();
            var secondRequest = await secondDb.Requests.SingleAsync();

            firstRequest.Destination = "Updated Dhaka destination";
            secondRequest.Destination = "Older conflicting destination";

            await firstDb.SaveChangesAsync();

            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
                () => secondDb.SaveChangesAsync());

            var storedRequest = await db.Requests
                .AsNoTracking()
                .SingleAsync();

            Assert.Equal(
                "Updated Dhaka destination",
                storedRequest.Destination);
        }

        private static HarvestBridgeDbContext CreateContext(
            SqliteConnection connection)
        {
            var options = new DbContextOptionsBuilder<HarvestBridgeDbContext>()
                .UseSqlite(connection)
                .Options;

            return new HarvestBridgeDbContext(options);
        }

        private static async Task InitializeAsync(HarvestBridgeDbContext db)
        {
            await db.Database.EnsureCreatedAsync();

            db.Users.AddRange(
                CreateUser(101, "Test Farmer", "farmer@example.test"),
                CreateUser(102, "Test Buyer", "buyer@example.test"));

            db.Crops.AddRange(
                new Crop
                {
                    Id = 1001,
                    Name = "Test tomatoes"
                },
                new Crop
                {
                    Id = 1002,
                    Name = "Test potatoes"
                });

            db.Grades.AddRange(
                new Grade
                {
                    Id = 2001,
                    CropId = 1001,
                    Code = "A"
                },
                new Grade
                {
                    Id = 2002,
                    CropId = 1002,
                    Code = "A"
                });

            await db.SaveChangesAsync();

            db.ChangeTracker.Clear();
        }

        private static ApplicationUser CreateUser(
            int id,
            string name,
            string email)
        {
            return new ApplicationUser
            {
                Id = id,
                DisplayName = name,
                UserName = email,
                NormalizedUserName = email.ToUpperInvariant(),
                Email = email,
                NormalizedEmail = email.ToUpperInvariant(),
                CooperativeId = Cooperative.PilotId
            };
        }

        private static Lot CreateLot()
        {
            return new Lot
            {
                CooperativeId = Cooperative.PilotId,
                FarmerId = 101,
                CropId = 1001,
                GradeId = 2001,
                AvailableG = 400000,
                PricePerKg = 100m,
                PaymentTerm = "CashOnDelivery",
                AdvancePercent = null,
                PickupPoint = "Test collection point",
                PickupStartUtc = StartUtc,
                PickupEndUtc = StartUtc.AddHours(2),
                PublicationState = "Published",
                OfferRevision = 1,
                PublishedAtUtc = StartUtc.AddDays(-1)
            };
        }

        private static BuyerRequest CreateRequest()
        {
            return new BuyerRequest
            {
                CooperativeId = Cooperative.PilotId,
                BuyerId = 102,
                CropId = 1001,
                GradeId = 2001,
                RequestedG = 500000,
                Destination = "Test Dhaka market",
                DeliveryStartUtc = StartUtc.AddDays(1),
                DeliveryEndUtc = StartUtc.AddDays(1).AddHours(2),
                Status = "Open",
                Revision = 1,
                SubmittedAtUtc = StartUtc.AddDays(-1)
            };
        }
    }
}