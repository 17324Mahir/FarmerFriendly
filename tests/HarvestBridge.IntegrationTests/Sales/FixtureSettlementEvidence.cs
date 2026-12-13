using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Settlement;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.IntegrationTests.Sales;

internal sealed class FixtureSettlementEvidence : ISettlementShipmentEvidence
{
    public bool RejectAppends { get; set; }

    public async Task<IReadOnlyList<DispatchedLine>> GetDispatchFactsAsync(SalesScope scope, long orderId,
        CancellationToken ct)
    {
        return await scope.Db.Database.SqlQuery<DispatchedLine>($"""
            SELECT LineId AS OrderLineId, COALESCE(DispatchedG, NetG) AS DispatchedG
            FROM FixtureBookings WHERE OrderId={orderId} AND State IN ('Dispatched', 'Received')
            """).ToListAsync(ct);
    }

    public async Task AppendReceivedAsync(SalesScope scope, long orderId, IReadOnlyList<long> lineIds,
        CancellationToken ct)
    {
        Assert.NotNull(scope.Db.Database.CurrentTransaction);
        foreach (var lineId in lineIds)
        {
            Assert.Equal(1, await scope.Db.Database.ExecuteSqlAsync($"""
                UPDATE FixtureBookings SET State='Received'
                WHERE OrderId={orderId} AND LineId={lineId} AND State='Dispatched'
                """, ct));
        }
        if (RejectAppends)
            throw new SalesError(409, "fixture_received_rejected", "The fixture rejected the receipt milestone.");
    }
}
