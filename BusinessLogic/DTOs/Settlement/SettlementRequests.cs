using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace HarvestBridge.BLL.DTOs.Settlement;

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
