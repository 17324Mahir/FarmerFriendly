
using System.Data;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using HarvestBridge.IntegrationTests.Sales;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Marketplace
{
    public class MarketplaceAllocationSqlServerTests
    {
        [MarketplaceSqlServerFact]
        public async Task Competing_plans_cannot_oversell_and_an_old_farmer_version_cannot_overwrite_stock()
        {
            var connection = Environment.GetEnvironmentVariable(
                IsolatedSqlServer.Variable)!;

            await using var fixture =
                await MarketplaceAllocationFixture.CreateSqlServerAsync(
                    connection);

            await using var oldFarmer = fixture.OpenUnit();
            var staleLot = await oldFarmer.Db.Lots.SingleAsync();

            var ready = 0;
            var start = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);

            async Task<bool> BookOne(int index)
            {
                await using var unit = fixture.OpenUnit();

                await using var transaction =
                    await unit.Db.Database.BeginTransactionAsync(
                        IsolationLevel.Serializable);

                var booking = fixture.Bookings[index];
                var plan = await unit.Scope.LockPlan(
                    fixture.PlanIds[index], CancellationToken.None);

                if (Interlocked.Increment(ref ready) == 2)
                {
                    start.SetResult();
                }

                await start.Task.WaitAsync(TimeSpan.FromSeconds(30));

                try
                {
                    await unit.Market.LockRequestsAndLotsAsync(
                        unit.Scope,
                        new[] { booking.RequestId },
                        new[] { fixture.LotId },
                        CancellationToken.None);

                    await unit.Market.ReserveLotsAsync(
                        unit.Scope, new[] { booking }, CancellationToken.None);

                    await unit.Market.FulfilRequestsAsync(
                        unit.Scope, new[] { booking }, CancellationToken.None);

                    plan.State = "Confirmed";
                    await unit.Db.SaveChangesAsync();
                    await transaction.CommitAsync();
                    return true;
                }
                catch (CommandException error)
                    when (error.Code == "stock_unavailable")
                {
                    await transaction.RollbackAsync();
                    return false;
                }
            }

            var results = await Task.WhenAll(BookOne(0), BookOne(1));

            Assert.Single(results.Where(success => success));
            Assert.Single(results.Where(success => !success));
            Assert.Equal(100000L,
                await fixture.Db.Lots.Select(lot => lot.AvailableG).SingleAsync());
            Assert.Equal(1, await fixture.Db.LotAllocations.CountAsync());
            Assert.Equal(1,
                await fixture.Db.Requests.CountAsync(
                    request => request.Status == "Fulfilled"));
            Assert.Equal(1,
                await fixture.Db.Requests.CountAsync(
                    request => request.Status == "Open"));

            staleLot.AvailableG = 350000;

            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
                () => oldFarmer.Db.SaveChangesAsync());

            Assert.Equal(100000L,
                await fixture.Db.Lots.Select(lot => lot.AvailableG).SingleAsync());
            Assert.Equal(1,
                await fixture.Db.Set<SalesPlan>().CountAsync(
                    plan => plan.State == "Confirmed"));
        }
    }

    public class MarketplaceSqlServerFactAttribute : FactAttribute
    {
        public MarketplaceSqlServerFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable(IsolatedSqlServer.Variable)))
            {
                Skip =
                    "Set HARVESTBRIDGE_TEST_SQLSERVER to a disposable SQL Server user database to run this test.";
            }
        }
    }
}