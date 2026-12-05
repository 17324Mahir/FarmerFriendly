using HarvestBridge.Api.Modules.Sales;
using HarvestBridge.Api.Modules.Sales.Contracts;
using HarvestBridge.Api.Modules.Sales.Orders;
using HarvestBridge.Api.Platform.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Sales;

internal sealed partial class FixtureModules : IMarketplaceOrderAllocation, ILogisticsOrderAllocation, ISettlementOrders
{
    public Task LockRequestsAndLotsAsync(SalesScope scope, IReadOnlyList<long> requestIds,
        IReadOnlyList<long> lotIds, CancellationToken ct) =>
        LockRows(scope, requestIds.Concat(lotIds), ct);

    public Task LockTripFareAndDaysAsync(SalesScope scope, long tripId, long fareOfferId,
        IReadOnlyList<long> bayDayIds, CancellationToken ct) =>
        LockRows(scope, new[] { tripId, fareOfferId }.Concat(bayDayIds), ct);

    private static async Task LockRows(SalesScope scope, IEnumerable<long> ids, CancellationToken ct)
    {
        Assert.NotNull(scope.Db.Database.CurrentTransaction);
        if (!scope.Db.Database.IsSqlServer()) return;
        foreach (var id in ids)
            await scope.Db.Database.SqlQuery<long>($"""
                SELECT Id AS [Value] FROM FixtureResources WITH (UPDLOCK,HOLDLOCK) WHERE Id={id}
                """).ToListAsync(ct);
    }

    public async Task ReserveLotsAsync(SalesScope scope, IReadOnlyList<BookedOrder> orders, CancellationToken ct)
    {
        foreach (var line in orders.SelectMany(o => o.Lines))
            if (await scope.Db.Database.ExecuteSqlAsync($"""
                UPDATE FixtureResources SET Grams=Grams-{line.NetG}
                WHERE Id={line.LotId} AND Grams>={line.NetG}
                """, ct) != 1)
                throw new SalesError(409, "stock_unavailable", "Insufficient stock.");
    }

    public async Task ReserveTransportAsync(SalesScope scope, long planId, long tripId, long fareOfferId,
        IReadOnlyList<BookedOrder> orders, CancellationToken ct)
    {
        var db = scope.Db;
        foreach (var order in orders)
        {
            foreach (var line in order.Lines)
            {
                if (await db.Database.ExecuteSqlAsync($"""
                    UPDATE FixtureResources SET Grams=Grams-{line.GrossG}, Crates=Crates-{line.Crates},
                    Fare=Fare-{line.FreightShareBdt} WHERE Id={tripId} AND Grams>={line.GrossG}
                    AND Crates>={line.Crates} AND Fare>={line.FreightShareBdt}
                    """, ct) != 1)
                    throw new SalesError(409, "trip_capacity", "Insufficient trip capacity.");
                foreach (var day in line.Days)
                {
                    if (await db.Database.ExecuteSqlAsync($"""
                        UPDATE FixtureResources SET Grams=Grams-{day.GrossG}, Crates=Crates-{day.Crates}
                        WHERE Id={day.BayDayId} AND Grams>={day.GrossG} AND Crates>={day.Crates} AND State='Open'
                        """, ct) != 1)
                        throw new SalesError(409, "storage_capacity", "Unavailable bay-day.");
                    await db.Database.ExecuteSqlAsync($"""
                        INSERT INTO FixtureStorageBookings (LineId,DayId,GrossG,Crates)
                        VALUES ({line.OrderLineId},{day.BayDayId},{day.GrossG},{day.Crates})
                        """, ct);
                }
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO FixtureBookings (LineId,LotId,OrderId,NetG,GrossG,Crates,Freight,State)
                    VALUES ({line.OrderLineId},{line.LotId},{order.OrderId},{line.NetG},{line.GrossG},
                        {line.Crates},{line.FreightShareBdt},'Reserved')
                    """, ct);
            }
        }
    }

    public async Task FulfilRequestsAsync(SalesScope scope, IReadOnlyList<BookedOrder> orders, CancellationToken ct)
    {
        foreach (var order in orders)
            Assert.Equal(1, await scope.Db.Database.ExecuteSqlAsync($"""
                UPDATE FixtureResources SET State='Fulfilled' WHERE Id={order.RequestId} AND State='Open'
                """, ct));
    }

    public sealed record Booking(long LineId, long LotId, long OrderId, long NetG, long GrossG,
        int Crates, decimal Freight, string State);

    public sealed record StorageBooking(long LineId, long DayId, long GrossG, int Crates);

    public async Task LockStockForReleaseAsync(SalesScope scope, IReadOnlyList<long> lineIds, CancellationToken ct)
    {
        var lotIds = await scope.Db.Database.SqlQuery<Booking>($"SELECT * FROM FixtureBookings")
            .Where(b => lineIds.Contains(b.LineId)).Select(b => b.LotId).Distinct().OrderBy(id => id).ToArrayAsync(ct);
        await LockRows(scope, lotIds, ct);
    }

    public async Task<TransportRelease> ReleaseUnusedTransportAsync(SalesScope scope, long planId,
        IReadOnlyList<long> lineIds, CancellationToken ct)
    {
        var db = scope.Db;
        var bookings = await db.Database.SqlQuery<Booking>($"SELECT * FROM FixtureBookings")
            .Where(row => lineIds.Contains(row.LineId)).ToListAsync(ct);
        if (bookings.Any(row => row.State is "Dispatched" or "Received"))
            throw new SalesError(409, "already_dispatched", "Dispatch has already occurred.");
        var pending = bookings.Where(row => row.State == "Collected").Select(row => row.LineId).ToArray();
        var unused = bookings.Where(row => row.State == "Reserved").ToArray();
        var closed = bookings.Where(row => row.State is "Released" or "Returned").Select(row => row.LineId).ToArray();
        var unusedIds = unused.Select(row => row.LineId).ToArray();
        var stored = await db.Database.SqlQuery<StorageBooking>($"SELECT * FROM FixtureStorageBookings")
            .Where(row => unusedIds.Contains(row.LineId)).ToArrayAsync(ct);
        foreach (var day in stored)
            await db.Database.ExecuteSqlAsync($"""
                UPDATE FixtureResources SET Grams=Grams+{day.GrossG}, Crates=Crates+{day.Crates} WHERE Id={day.DayId}
                """, ct);
        foreach (var line in unused)
        {
            await db.Database.ExecuteSqlAsync($"""
                UPDATE FixtureResources SET Grams=Grams+{line.GrossG}, Crates=Crates+{line.Crates}, Fare=Fare+{line.Freight}
                WHERE Id={AppendixA.Trip}
                """, ct);
            Assert.Equal(1, await db.Database.ExecuteSqlAsync(
                $"UPDATE FixtureBookings SET State='Releasing' WHERE LineId={line.LineId} AND State='Reserved'", ct));
        }
        return new(unused.Select(x => x.LineId).ToArray(), pending, closed, unused.Sum(x => x.GrossG),
            unused.Sum(x => x.Crates), unused.Sum(x => x.Freight), stored.Sum(x => x.GrossG), stored.Sum(x => x.Crates));
    }

    public async Task<long> ReleaseUnusedStockAsync(SalesScope scope, IReadOnlyList<long> unusedLineIds, CancellationToken ct)
    {
        var db = scope.Db;
        var items = await db.Database.SqlQuery<Booking>($"SELECT * FROM FixtureBookings WHERE State='Releasing'")
            .Where(row => unusedLineIds.Contains(row.LineId)).ToListAsync(ct);
        foreach (var line in items)
        {
            Assert.Equal(1, await db.Database.ExecuteSqlAsync(
                $"UPDATE FixtureBookings SET State='Released' WHERE LineId={line.LineId} AND State='Releasing'", ct));
            await db.Database.ExecuteSqlAsync($"UPDATE FixtureResources SET Grams=Grams+{line.NetG} WHERE Id={line.LotId}", ct);
        }
        return items.Sum(x => x.NetG);
    }

    public async Task RecordCancellationAsync(SalesScope scope, long orderId, CurrentActor actor, string reason, CancellationToken ct)
    {
        await scope.Db.Database.ExecuteSqlAsync($"""
            INSERT INTO FixtureCancellations (OrderId)
            SELECT {orderId} WHERE NOT EXISTS (SELECT 1 FROM FixtureCancellations WHERE OrderId={orderId})
            """, ct);
    }

    public async Task<ShipmentProgress> ShipmentProgressAsync(SalesScope scope, long orderId, CancellationToken ct)
    {
        var lines = await scope.Db.Database.SqlQuery<Booking>($"SELECT * FROM FixtureBookings WHERE OrderId={orderId}").ToListAsync(ct);
        var events = lines.Where(x => x.State is "Collected" or "Dispatched" or "Received" or "Returned")
            .Select(x => new OrderMilestone(x.LineId, x.State, Delivery)).ToArray();
        return new(orderId, events, lines.Any(x => x.State == "Collected"));
    }

    public async Task<SettlementProgress> SettlementProgressAsync(SalesScope scope, long orderId, CancellationToken ct)
    {
        var lines = await scope.Db.Database.SqlQuery<Booking>($"SELECT * FROM FixtureBookings WHERE OrderId={orderId}").ToListAsync(ct);
        return new(orderId, lines.Count > 0 && lines.All(x => x.State == "Received"), false, 0m, null, 0m);
    }
}
