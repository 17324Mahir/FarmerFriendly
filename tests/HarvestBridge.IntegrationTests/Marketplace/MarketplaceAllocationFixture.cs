using System.Data;
using HarvestBridge.BLL.Services.Marketplace;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using HarvestBridge.IntegrationTests.Sales;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests.Marketplace
{
    internal sealed class MarketplaceAllocationFixture : IAsyncDisposable
    {
        private readonly List<BuyerRequest> requests = new();
        private readonly List<QuoteVersion> quotes = new();
        private readonly Func<HarvestBridgeDbContext> createContext;
        private readonly SqliteConnection? sqlite;
        private readonly IsolatedSqlServer? sql;
        private readonly ServiceProvider services;

        private MarketplaceAllocationFixture(
            HarvestBridgeDbContext db,
            Func<HarvestBridgeDbContext> createContext,
            bool includeEvidence,
            SqliteConnection? sqlite = null,
            IsolatedSqlServer? sql = null)
        {
            this.createContext = createContext;
            this.sqlite = sqlite;
            this.sql = sql;

            var registrations = new ServiceCollection();
            registrations.AddSingleton<ILogisticsOrderAllocation>(Logistics);

            if (includeEvidence)
            {
                registrations.AddSingleton<IMarketplaceCustodyEvidence>(Evidence);
            }

            services = registrations.BuildServiceProvider();
            Unit = new AllocationUnit(db, services);
        }

        internal AllocationUnit Unit { get; }

        internal HarvestBridgeDbContext Db => Unit.Db;

        internal AllocationLogistics Logistics { get; } = new();

        internal AllocationEvidence Evidence { get; } = new();

        internal List<BookedOrder> Bookings { get; } = new();

        internal long[] PlanIds { get; private set; } = Array.Empty<long>();

        internal long[] LotIds { get; private set; } = Array.Empty<long>();

        internal long LotId => LotIds[0];

        internal long FirstPlanId => PlanIds[0];

        internal static async Task<MarketplaceAllocationFixture> CreateAsync(
            long firstGrams = 150000,
            long secondGrams = 100000,
            bool createOrders = true,
            bool includeEvidence = true,
            bool separateLots = false)
        {
            var connection = new SqliteConnection(
                "Data Source=:memory:;Foreign Keys=True");
            await connection.OpenAsync();

            var options = new DbContextOptionsBuilder<HarvestBridgeDbContext>()
                .UseSqlite(connection).Options;

            var fixture = new MarketplaceAllocationFixture(
                new HarvestBridgeDbContext(options),
                () => new HarvestBridgeDbContext(options),
                includeEvidence,
                sqlite: connection);

            try
            {
                await fixture.Db.Database.EnsureCreatedAsync();
                await fixture.SeedAsync(
                    firstGrams, secondGrams, createOrders, false, separateLots);
                return fixture;
            }
            catch
            {
                await fixture.DisposeAsync();
                throw;
            }
        }

        internal static async Task<MarketplaceAllocationFixture> CreateSqlServerAsync(
            string connectionString)
        {
            var sandbox = new IsolatedSqlServer(connectionString);
            var builder = new DbContextOptionsBuilder<SalesTestDbContext>();
            sandbox.Configure(builder);
            var options = builder.Options;
            var db = new SalesTestDbContext(options, sandbox);

            var fixture = new MarketplaceAllocationFixture(
                db,
                () => new SalesTestDbContext(options, sandbox),
                true,
                sql: sandbox);

            try
            {
                await sandbox.Create(db);
                await fixture.SeedAsync(300000, 300000, true, true);
                return fixture;
            }
            catch
            {
                await fixture.DisposeAsync();
                throw;
            }
        }

        internal AllocationUnit OpenUnit()
        {
            return new AllocationUnit(createContext(), services);
        }

        internal async Task RunAsync(Func<AllocationUnit, Task> action)
        {
            Db.ChangeTracker.Clear();

            await using var transaction =
                await Db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            try
            {
                await action(Unit);
                await transaction.CommitAsync();
            }
            finally
            {
                Db.ChangeTracker.Clear();
            }
        }

        internal async Task BookAsync()
        {
            await RunAsync(async unit =>
            {
                var plan = await unit.Scope.LockPlan(
                    FirstPlanId, CancellationToken.None);

                await unit.Market.LockRequestsAndLotsAsync(
                    unit.Scope,
                    Bookings.Select(order => order.RequestId).ToArray(),
                    Bookings.SelectMany(order => order.Lines)
                        .Select(line => line.LotId).Distinct().ToArray(),
                    CancellationToken.None);

                await unit.Market.ReserveLotsAsync(
                    unit.Scope, Bookings, CancellationToken.None);

                await unit.Market.FulfilRequestsAsync(
                    unit.Scope, Bookings, CancellationToken.None);

                plan.State = "Confirmed";
                plan.ConfirmedAtUtc = At(2);
                await Db.SaveChangesAsync();
            });
        }

        internal async Task PersistOrdersAsync()
        {
            var orders = new List<SalesOrder>();

            for (var index = 0; index < quotes.Count; index++)
            {
                var quote = quotes[index];
                var order = new SalesOrder
                {
                    PlanId = PlanIds[index],
                    PlanRequestId = quote.PlanRequestId,
                    RequestId = requests[index].Id,
                    QuoteVersionId = quote.Id,
                    BuyerId = quote.BuyerId,
                    ConfirmedAtUtc = At(2)
                };

                order.Lines.Add(new OrderLine
                {
                    QuoteVersionId = quote.Id,
                    QuoteLineId = quote.Lines.Single().Id
                });

                orders.Add(order);
                Db.Add(order);
            }

            await Db.SaveChangesAsync();
            Bookings.Clear();

            for (var index = 0; index < orders.Count; index++)
            {
                var order = orders[index];
                var source = quotes[index].Lines.Single();

                Bookings.Add(new BookedOrder(
                    order.Id,
                    order.RequestId,
                    order.BuyerId,
                    new[]
                    {
                        new BookedSource(
                            order.Lines.Single().Id,
                            source.LotId,
                            source.NetG,
                            source.GrossG,
                            source.Crates,
                            source.FreightShareBdt,
                            Array.Empty<BookedDay>())
                    }));
            }
        }

        internal MarketplaceCustodyFacts Facts(
            int index,
            long? returnedG = null,
            bool dispatched = false)
        {
            var booking = Bookings[index];
            var line = booking.Lines[0];

            return new MarketplaceCustodyFacts
            {
                PlanId = PlanIds[index],
                OrderId = booking.OrderId,
                OrderLineId = line.OrderLineId,
                LotId = line.LotId,
                CollectedG = line.NetG,
                ReturnedG = returnedG ?? 0,
                HasDispatched = dispatched
            };
        }

        private async Task SeedAsync(
            long firstGrams,
            long secondGrams,
            bool createOrders,
            bool separatePlans,
            bool separateLots = false)
        {
            var farmer = User("farmer");
            var buyer = User("buyer");
            var coordinator = User("coordinator");

            var grade = new Grade
            {
                CropId = 1,
                Code = "Allocation-A",
                IsActive = true
            };

            Db.Users.AddRange(farmer, buyer, coordinator);
            Db.Grades.Add(grade);
            await Db.SaveChangesAsync();

            Lot NewLot() => new Lot
            {
                CooperativeId = 1,
                FarmerId = farmer.Id,
                CropId = 1,
                GradeId = grade.Id,
                AvailableG = 400000,
                PricePerKg = 80m,
                PaymentTerm = "CashOnDelivery",
                PickupPoint = "Fixture collection point",
                PickupStartUtc = At(8),
                PickupEndUtc = At(12),
                PublicationState = "Published",
                OfferRevision = 1,
                PublishedAtUtc = At(0)
            };

            var lot = NewLot();
            var secondLot = separateLots ? NewLot() : lot;
            Db.Lots.Add(lot);

            if (separateLots)
            {
                Db.Lots.Add(secondLot);
            }

            var plans = new List<SalesPlan>();

            for (var index = 0; index < (separatePlans ? 2 : 1); index++)
            {
                var plan = new SalesPlan
                {
                    CooperativeId = 1,
                    CoordinatorId = coordinator.Id,
                    TripId = 301,
                    Round = 1,
                    State = "Quoted",
                    CreatedAtUtc = At(0)
                };

                plans.Add(plan);
                Db.Add(plan);
            }

            var quantities = new[] { firstGrams, secondGrams };

            foreach (var grams in quantities)
            {
                var request = new BuyerRequest
                {
                    CooperativeId = 1,
                    BuyerId = buyer.Id,
                    AssignedCoordinatorId = coordinator.Id,
                    CropId = 1,
                    GradeId = grade.Id,
                    RequestedG = grams,
                    Destination = "Fixture destination",
                    DeliveryStartUtc = At(14),
                    DeliveryEndUtc = At(18),
                    SubmittedAtUtc = At(1)
                };

                requests.Add(request);
                Db.Requests.Add(request);
            }

            await Db.SaveChangesAsync();

            LotIds = new[] { lot.Id, secondLot.Id };
            PlanIds = new[]
            {
                plans[0].Id,
                separatePlans ? plans[1].Id : plans[0].Id
            };

            var members = requests.Select((request, index) => new PlanRequest
            {
                PlanId = PlanIds[index],
                RequestId = request.Id
            }).ToArray();

            Db.AddRange(members);
            await Db.SaveChangesAsync();

            for (var index = 0; index < quantities.Length; index++)
            {
                var grams = quantities[index];

                var quote = new QuoteVersion
                {
                    PlanRequestId = members[index].Id,
                    Round = 1,
                    RequestRevision = 1,
                    TripId = 301,
                    FareOfferId = 302,
                    BuyerId = buyer.Id,
                    Destination = "Fixture destination",
                    DeliveryStartUtc = At(14),
                    DeliveryEndUtc = At(18),
                    TripDestination = "Fixture destination",
                    PickupFromUtc = At(8),
                    PickupToUtc = At(12),
                    DeliverFromUtc = At(14),
                    DeliverToUtc = At(18),
                    IssuedBy = coordinator.Id,
                    IssuedAtUtc = At(1),
                    Acceptance = new QuoteAcceptance
                    {
                        AcceptedBy = buyer.Id,
                        AcceptedAtUtc = At(2)
                    }
                };

                quote.Lines.Add(new QuoteLine
                {
                    LotId = LotIds[index],
                    OfferRevision = 1,
                    FarmerId = farmer.Id,
                    FarmLabel = "Fixture farmer",
                    CropId = 1,
                    GradeId = grade.Id,
                    PickupPoint = "Fixture collection point",
                    PickupStartUtc = At(8),
                    PickupEndUtc = At(12),
                    NetG = grams,
                    GrossG = grams + 1000,
                    Crates = 10,
                    PricePerKgBdt = 80m,
                    TermCode = "CashOnDelivery",
                    ProduceValueBdt = grams * 80m / 1000m,
                    FreightShareBdt = 100m
                });

                quotes.Add(quote);
                Db.Add(quote);
            }

            await Db.SaveChangesAsync();

            if (createOrders)
            {
                await PersistOrdersAsync();
            }

            Db.ChangeTracker.Clear();
        }

        private static ApplicationUser User(string label)
        {
            var email = label + "@allocation.example.test";

            return new ApplicationUser
            {
                CooperativeId = 1,
                DisplayName = label,
                UserName = email,
                NormalizedUserName = email.ToUpperInvariant(),
                Email = email,
                NormalizedEmail = email.ToUpperInvariant()
            };
        }

        internal static DateTime At(int hour)
        {
            return new DateTime(
                2030, 1, 10, hour, 0, 0, DateTimeKind.Utc);
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await services.DisposeAsync();

            if (sqlite is not null)
            {
                await sqlite.DisposeAsync();
            }

            if (sql is not null)
            {
                await sql.CleanUp();
            }
        }
    }

    internal sealed class AllocationUnit : IAsyncDisposable
    {
        internal AllocationUnit(
            HarvestBridgeDbContext db,
            IServiceProvider services)
        {
            Db = db;
            var repository = new LotAllocationRepository(db);
            Market = new MarketplaceOrderAllocation(repository);
            Custody = new MarketplaceCustody(repository);
            Scope = new SalesScope(db, services, new SalesRepository(db));
        }

        internal HarvestBridgeDbContext Db { get; }

        internal MarketplaceOrderAllocation Market { get; }

        internal MarketplaceCustody Custody { get; }

        internal SalesScope Scope { get; }

        public ValueTask DisposeAsync()
        {
            return Db.DisposeAsync();
        }
    }

    internal sealed class AllocationEvidence : IMarketplaceCustodyEvidence
    {
        internal Dictionary<long, MarketplaceCustodyFacts> Records { get; } = new();

        public Task<MarketplaceCustodyFacts?> ReadAsync(
            SalesScope scope,
            long orderLineId,
            CancellationToken ct)
        {
            Records.TryGetValue(orderLineId, out var facts);
            return Task.FromResult(facts);
        }
    }

    internal sealed class AllocationLogistics : ILogisticsOrderAllocation
    {
        internal List<OrderMilestone> Milestones { get; } = new();

        public Task<ShipmentProgress> ShipmentProgressAsync(
            SalesScope scope,
            long orderId,
            CancellationToken ct)
        {
            return Task.FromResult(
                new ShipmentProgress(orderId, Milestones.ToArray(), false));
        }

        public Task LockTripFareAndDaysAsync(
            SalesScope scope,
            long tripId,
            long fareOfferId,
            IReadOnlyList<long> bayDayIds,
            CancellationToken ct)
        {
            throw new NotSupportedException(
                "This fixture tests Marketplace ports directly.");
        }

        public Task ReserveTransportAsync(
            SalesScope scope,
            long planId,
            long tripId,
            long fareOfferId,
            IReadOnlyList<BookedOrder> orders,
            CancellationToken ct)
        {
            throw new NotSupportedException(
                "This fixture tests Marketplace ports directly.");
        }

        public Task<TransportRelease> ReleaseUnusedTransportAsync(
            SalesScope scope,
            long planId,
            IReadOnlyList<long> lineIds,
            CancellationToken ct)
        {
            throw new NotSupportedException(
                "This fixture tests Marketplace ports directly.");
        }
    }
}