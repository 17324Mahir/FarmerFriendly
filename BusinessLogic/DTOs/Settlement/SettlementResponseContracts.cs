namespace HarvestBridge.BLL.DTOs.Settlement;

public sealed record SettlementLineResponse(long OrderLineId, long? DispatchedG,
    decimal AdvanceDueBdt, decimal AdvancePaidBdt);
public sealed record SettlementPaymentResponse(long PaymentId, long? OrderLineId, string Kind,
    string Method, decimal Amount, string Reference, int RecordedBy, DateTime OccurredAtUtc,
    DateTime RecordedAtUtc);
public sealed record SettlementSummaryResponse(long OrderId, long? ReceiptId, bool ReceiptIssued,
    decimal AdvancesPaidBdt, decimal? BalanceDueBdt, decimal RefundableCreditBdt,
    IReadOnlyList<SettlementLineResponse> Lines, IReadOnlyList<SettlementPaymentResponse>? Payments);
public sealed record PaymentRecordedResponse(long PaymentId, long OrderId, long? OrderLineId,
    decimal Amount, string Kind, string Method, string Reference, DateTime OccurredAtUtc,
    DateTime RecordedAtUtc, decimal? BalanceDueBdt, decimal RefundableCreditBdt);
public sealed record ReceiptCreatedResponse(long ReceiptId, long OrderId, decimal InvoiceTotal,
    decimal DueAtIssue, decimal CreditAtIssue);
public sealed record ReceiptLineResponse(long OrderLineId, string FarmLabel, long DispatchedG,
    long DeliveredG, long AcceptedG, long RejectedG, long ShortG, string? DiscrepancyNote,
    decimal PricePerKg, decimal AcceptedValue, decimal FreightShare, decimal StorageShare,
    decimal AdvancePaidAtIssue);
public sealed record ReceiptResponse(long ReceiptId, long OrderId, DateTime IssuedAtUtc,
    decimal ProduceTotal, decimal FreightTotal, decimal StorageTotal, decimal InvoiceTotal,
    decimal NetPaidAtIssue, decimal DueAtIssue, decimal CreditAtIssue,
    IReadOnlyList<ReceiptLineResponse> Lines);
public sealed record DisputeResponse(long DisputeId, long ReceiptId, long OrderLineId,
    DateTime OpenedAtUtc, string Reason, string Status, string? Decision, DateTime? ResolvedAtUtc,
    string Etag);
public sealed record DisputesPageResponse(IReadOnlyList<DisputeResponse> Items, string? NextCursor);
