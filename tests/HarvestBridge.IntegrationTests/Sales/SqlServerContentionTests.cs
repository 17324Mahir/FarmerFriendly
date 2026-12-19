using System.Globalization;
using System.Net;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;
using static HarvestBridge.IntegrationTests.Sales.FixtureModules;

namespace HarvestBridge.IntegrationTests.Sales;

public sealed class SqlServerContentionTests(ITestOutputHelper output)
{
    private const string TrialVariable = "HARVESTBRIDGE_CONTENTION_TRIALS";
    private const long LotId = 11;
    private const long LotGrams = 1_000_000;
    private const long OrderGrams = 100_000;
    private const long OrderGrossGrams = 110_000;
    private const int OrderCrates = 5;
    private const decimal OrderFare = 4_000m;
    private const int WinnerCount = (int)(LotGrams / OrderGrams);

    private sealed record Submission(long PlanId, long RequestId, string Tag, Guid Key);

    [SqlServerFact]
    public async Task Fifty_competing_plans_commit_only_the_ten_the_lot_can_supply()
    {
        var count = Environment.GetEnvironmentVariable(TrialVariable) ?? "1";
        Assert.True(int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var trials)
            && trials is >= 1 and <= 100, $"{TrialVariable} must be an integer between 1 and 100.");
        var connection = Environment.GetEnvironmentVariable(IsolatedSqlServer.Variable)!;
        for (var trial = 1; trial <= trials; trial++)
        {
            output.WriteLine($"Starting stock contention trial {trial} of {trials}.");
            await RunTrial(connection);
            output.WriteLine($"Trial {trial} verified {WinnerCount} commits and {ContentionCount - WinnerCount} rollbacks.");
        }
    }

    private static async Task RunTrial(string connection)
    {
        await using var api = new SalesApi(connection);
        await api.Initialize();
        var submissions = await api.Inspect(SeedAcceptedPlans);
        using var coordinator = await api.Browser("coordinator");

        // Each HTTP request opens its own transaction, using the same coordinator's valid session.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<SalesReply> Confirm(Submission submission)
        {
            await start.Task;
            return await coordinator.Send(HttpMethod.Post, $"plans/{submission.PlanId}/confirm",
                HttpStatusCode.Created, new { round = 1 }, submission.Tag, submission.Key,
                alternative: HttpStatusCode.Conflict);
        }
        var responses = submissions.Select(Confirm).ToArray();
        start.SetResult();
        var replies = await Task.WhenAll(responses);
        var winners = new List<Submission>();
        foreach (var (submission, reply) in submissions.Zip(replies))
        {
            if (reply.Status == HttpStatusCode.Created)
            {
                var order = Assert.Single(reply.Body.GetProperty("orders").EnumerateArray());
                Assert.Equal(submission.RequestId.ToString(CultureInfo.InvariantCulture),
                    order.GetProperty("requestId").GetString());
                winners.Add(submission);
            }
            else
            {
                Assert.Equal("stock_unavailable", reply.Text("code"));
            }
        }
        Assert.Equal(WinnerCount, winners.Count);

        var winnerPlanIds = winners.Select(w => w.PlanId).Order().ToArray();
        var winnerRequestIds = winners.Select(w => w.RequestId).Order().ToArray();
        var winnerKeys = winners.Select(w => w.Key).Order().ToArray();
        await api.Inspect(async db =>
        {
            var plans = await db.Set<SalesPlan>().OrderBy(p => p.Id).Select(p => new { p.Id, p.State }).ToListAsync();
            Assert.Equal(ContentionCount, plans.Count);
            foreach (var plan in plans)
                Assert.Equal(winnerPlanIds.Contains(plan.Id) ? "Confirmed" : "Quoted", plan.State);

            Assert.Equal(winnerRequestIds, await db.Set<SalesOrder>().OrderBy(o => o.RequestId)
                .Select(o => o.RequestId).ToArrayAsync());
            Assert.Equal(WinnerCount, await db.Set<OrderLine>().CountAsync());
            Assert.Equal(winnerKeys, (await db.Set<CommandResult>().Select(r => r.SubmissionKey).ToArrayAsync()).Order());
            Assert.Equal(winnerPlanIds, await db.Set<PlanEvent>().Where(e => e.Kind == "Confirmed")
                .OrderBy(e => e.PlanId).Select(e => e.PlanId).ToArrayAsync());

            var bookings = await db.Database.SqlQuery<Booking>($"SELECT * FROM FixtureBookings").ToArrayAsync();
            Assert.Equal(WinnerCount, bookings.Length);
            Assert.All(bookings, booking =>
            {
                Assert.Equal(LotId, booking.LotId);
                Assert.Equal(OrderGrams, booking.NetG);
                Assert.Equal("Reserved", booking.State);
            });
            Assert.Equal(LotGrams, bookings.Sum(b => b.NetG));
            Assert.Equal(0L, (await db.Lots.SingleAsync(l => l.Id == LotId)).AvailableG);
            Assert.Equal(WinnerCount, await db.LotAllocations.CountAsync(a => a.LotId == LotId && a.State == "Reserved"));
            var trip = (await ResourceAsync(db, ContentionTrip))!;
            Assert.Equal((ContentionCount - WinnerCount) * OrderGrossGrams, trip.Grams);
            Assert.Equal((ContentionCount - WinnerCount) * OrderCrates, trip.Crates);
            Assert.Equal((ContentionCount - WinnerCount) * OrderFare, trip.Fare);
            var fulfilled = await db.Requests.Where(r => r.Status == "Fulfilled")
                .OrderBy(r => r.Id).Select(r => r.Id).ToArrayAsync();
            Assert.Equal(winnerRequestIds, fulfilled);
            return true;
        });
    }

    private static async Task<Submission[]> SeedAcceptedPlans(HarvestBridgeDbContext db)
    {
        // This case starts with accepted quotes. The HTTP workflow tests exercise drafting and consent.
        await using var tx = await db.Database.BeginTransactionAsync();
        var lot = await db.Lots.SingleAsync(l => l.Id == LotId);
        var coordinator = (await ResourceAsync(db, AppendixA.Trip))!.OwnerId;
        var buyer = (await db.Requests.SingleAsync(r => r.Id == AppendixA.FirstRequest)).BuyerId;
        var operatorId = (await ResourceAsync(db, AppendixA.Fare))!.OwnerId;
        lot.AvailableG = LotGrams;
        var requests = Enumerable.Range(0, ContentionCount).Select(_ => Request(buyer, OrderGrams)).ToArray();
        foreach (var request in requests) request.AssignedCoordinatorId = coordinator;
        db.Requests.AddRange(requests);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO FixtureResources (Id,Grams,Crates,OwnerId,State,Fare)
            VALUES ({ContentionTrip},{ContentionCount * OrderGrossGrams},{ContentionCount * OrderCrates},
                {coordinator},'Open',{ContentionCount * OrderFare})
            """);
        var now = DateTime.UtcNow;
        var plans = new List<SalesPlan>(ContentionCount);
        foreach (var request in requests)
        {
            var plan = new SalesPlan
            {
                CooperativeId = 1, CoordinatorId = coordinator, TripId = ContentionTrip,
                State = "Quoted", Round = 1, CreatedAtUtc = now
            };
            plan.Requests.Add(new PlanRequest { RequestId = request.Id });
            plans.Add(plan);
        }
        db.AddRange(plans);
        await db.SaveChangesAsync();
        foreach (var plan in plans)
        {
            var member = plan.Requests.Single();
            var fareId = FirstContentionFare + plan.Id - 1;
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO FixtureResources (Id,Grams,Crates,OwnerId,State,Fare)
                VALUES ({fareId},0,0,{operatorId},'Approved',{OrderFare})
                """);
            var quote = new QuoteVersion
            {
                PlanRequest = member, BuyerId = buyer, Round = plan.Round, RequestRevision = 1,
                TripId = ContentionTrip, FareOfferId = fareId, Destination = Destination,
                TripDestination = Destination, PickupFromUtc = Pickup, PickupToUtc = Pickup.AddHours(2),
                DeliverFromUtc = Delivery, DeliverToUtc = Delivery.AddHours(2),
                DeliveryStartUtc = Delivery, DeliveryEndUtc = Delivery.AddHours(2), IssuedBy = coordinator,
                IssuedAtUtc = now, Acceptance = new QuoteAcceptance { AcceptedBy = buyer, AcceptedAtUtc = now }
            };
            quote.Lines.Add(new QuoteLine
            {
                LotId = LotId, OfferRevision = lot.OfferRevision, FarmerId = lot.FarmerId,
                FarmLabel = "farm-1", CropId = 1, GradeId = 2, PickupPoint = "Cooperative collection",
                PickupStartUtc = Pickup, PickupEndUtc = Pickup.AddHours(2), NetG = OrderGrams,
                GrossG = OrderGrossGrams, Crates = OrderCrates, PricePerKgBdt = 100m,
                TermCode = "CashOnDelivery", ProduceValueBdt = OrderGrams / 1_000m * 100m,
                FreightShareBdt = OrderFare
            });
            db.Add(quote);
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return plans.Select(plan =>
            new Submission(plan.Id, plan.Requests.Single().RequestId, SalesHttp.Tag(plan.Version), Guid.NewGuid())).ToArray();
    }
}
