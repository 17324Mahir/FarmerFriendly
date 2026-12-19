using HarvestBridge.BLL;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests.Marketplace
{
    public class MarketplaceModelTests
    {
        private static readonly DateTime StartUtc =
            new DateTime(2030, 1, 2, 4, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void Sql_server_model_matches_the_shared_migration_snapshot()
        {
            // Use the same Identity schema version as the API without opening a database.
            using var provider = new ServiceCollection().AddBusinessLogic(null).BuildServiceProvider();
            using var scope = provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();
            Assert.False(db.Database.HasPendingModelChanges());
        }

        [Fact]
        public async Task Fresh_database_has_the_portal_grade_but_no_inventory_or_requests()
        {
            await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
            await connection.OpenAsync();
            await using var db = CreateContext(connection);
            await db.Database.EnsureCreatedAsync();

            var grade = await db.Grades.Include(g => g.Crop).SingleAsync(g => g.Id == 2);
            Assert.Equal("A", grade.Code);
            Assert.True(grade.IsActive);
            Assert.Equal(1L, grade.CropId);
            Assert.Equal("Tomatoes", grade.Crop!.Name);
            Assert.True(grade.Crop.IsActive);
            Assert.False(await db.Lots.AnyAsync());
            Assert.False(await db.Requests.AnyAsync());
        }

        [Fact]
        public async Task Plan_and_quote_protect_their_sources_before_confirmation()
        {
            await using var fixture = await MarketplaceAllocationFixture.CreateAsync(createOrders: false);
            var db = fixture.Db;

            var requestError = await Assert.ThrowsAsync<SqliteException>(
                () => db.Requests.ExecuteDeleteAsync());
            var lotError = await Assert.ThrowsAsync<SqliteException>(
                () => db.Lots.ExecuteDeleteAsync());

            Assert.Contains("FOREIGN KEY", requestError.Message);
            Assert.Contains("FOREIGN KEY", lotError.Message);
            Assert.Equal(2, await db.Set<PlanRequest>().CountAsync());
            Assert.Equal(2, await db.Set<QuoteLine>().CountAsync());
        }

        [Fact]
        public async Task Revising_a_lot_preserves_the_quoted_crop_and_grade_pair()
        {
            await using var fixture = await MarketplaceAllocationFixture.CreateAsync();
            var db = fixture.Db;
            var lot = await db.Lots.SingleAsync();
            var acceptedGradeId = lot.GradeId;
            lot.GradeId = 2;
            lot.OfferRevision++;
            await db.SaveChangesAsync();

            var lines = await db.Set<QuoteLine>().ToListAsync();
            Assert.All(lines, line => Assert.Equal(acceptedGradeId, line.GradeId));

            // Both IDs exist, but the accepted grade belongs to tomatoes.
            var otherCrop = new Crop { Name = "Test potatoes" };
            db.Crops.Add(otherCrop);
            await db.SaveChangesAsync();
            lines[0].CropId = otherCrop.Id;
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("FOREIGN KEY", Assert.IsType<SqliteException>(error.InnerException).Message);
        }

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
