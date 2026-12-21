using System.Data;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using HarvestBridge.IntegrationTests.Sales;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Logistics;

internal sealed class LogisticsSqlServerTheoryAttribute : TheoryAttribute
{
    public LogisticsSqlServerTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(IsolatedSqlServer.Variable)))
            Skip = "Set HARVESTBRIDGE_TEST_SQLSERVER to a disposable SQL Server test database.";
    }
}

public sealed class LogisticsSqlServerTests
{
    [LogisticsSqlServerTheory]
    [InlineData("grams")]
    [InlineData("crates")]
    public async Task Two_plans_cannot_overbook_either_trip_dimension(string dimension)
    {
        await using var fixture = await LogisticsAllocationFixture.CreateAsync(
            sqlConnection: Environment.GetEnvironmentVariable(IsolatedSqlServer.Variable)!);
        var trip = await fixture.Db.Trips.SingleAsync();
        trip.MaxGrossG = dimension == "grams" ? 500000 : 1000000;
        trip.MaxCrates = dimension == "crates" ? 15 : 50;
        foreach (var lot in await fixture.Db.Lots.ToListAsync()) lot.AvailableG = 1000000;
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();
        var ready = 0;
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> Book(long planId)
        {
            await using var unit = fixture.Market.OpenUnit();
            await using var tx = await unit.Db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await unit.Scope.LockPlan(planId, CancellationToken.None);
            if (Interlocked.Increment(ref ready) == 2) start.SetResult();
            await start.Task.WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                await fixture.ReservePlanAsync(unit, planId);
                await tx.CommitAsync();
                return true;
            }
            catch (CommandException error) when (error.Code == "trip_capacity")
            {
                await tx.RollbackAsync();
                return false;
            }
        }
        var outcomes = await Task.WhenAll(fixture.Market.PlanIds.Distinct().Select(Book));
        Assert.Single(outcomes, value => value);
        Assert.Single(outcomes, value => !value);
        var reservations = await fixture.Db.TripReservations.AsNoTracking().ToArrayAsync();
        var stored = await fixture.Db.Trips.AsNoTracking().SingleAsync();
        Assert.Single(reservations);
        Assert.Equal(reservations.Sum(r => r.GrossG), stored.UsedGrossG);
        Assert.Equal(reservations.Sum(r => r.Crates), stored.UsedCrates);
        Assert.Equal(reservations.Sum(r => r.FreightShareBdt), stored.CommittedFareBdt);
        Assert.Equal(1, await fixture.Db.Set<SalesPlan>().CountAsync(p => p.State == "Confirmed"));
    }
}