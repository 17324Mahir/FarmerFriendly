using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using HarvestBridge.Api.Modules.Sales;

namespace HarvestBridge.Api.Modules.Settlement;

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

public sealed record RecordPayment(
    [Required, MaxLength(24)] string Kind,
    [Required, MaxLength(12)] string Method,
    [Required, MaxLength(100)] string Reference,
    decimal Amount,
    DateTime OccurredAtUtc,
    [Range(1, long.MaxValue)] long? OrderLineId);

public sealed record ReceiveLine(
    [Range(1, long.MaxValue)] long OrderLineId,
    [property: JsonRequired]
    [Range(0, long.MaxValue)] long DeliveredG,
    [property: JsonRequired]
    [Range(0, long.MaxValue)] long AcceptedG,
    [MaxLength(500)] string? DiscrepancyNote);

public sealed record IssueReceipt([Required, MinLength(1)] ReceiveLine?[] Lines);

public sealed record OpenDispute(
    [Range(1, long.MaxValue)] long ReceiptId,
    [Range(1, long.MaxValue)] long OrderLineId,
    [Required, MaxLength(500)] string Reason);

public sealed record ResolveDispute([Required, MaxLength(500)] string Decision);
