using HarvestBridge.BLL.Services.Sales;

namespace HarvestBridge.BLL.Services.Settlement;

public sealed record DispatchedLine(long OrderLineId, long DispatchedG);

// The Logistics adapter reads dispatch and records physical receipt on the caller's context.
// AppendReceivedAsync must use the active plan transaction and leave commit to the caller.
public interface ISettlementShipmentEvidence
{
    Task<IReadOnlyList<DispatchedLine>> GetDispatchFactsAsync(SalesScope scope, long orderId, CancellationToken ct);
    Task AppendReceivedAsync(SalesScope scope, long orderId, IReadOnlyList<long> lineIds, CancellationToken ct);
}

// Logistics calls this after taking the plan lock and before collecting the line.
public interface IAdvanceGate
{
    Task EnsureCollectableAsync(SalesScope scope, long orderLineId, CancellationToken ct);
}
