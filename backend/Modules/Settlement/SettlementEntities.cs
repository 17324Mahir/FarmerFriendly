namespace HarvestBridge.Api.Modules.Settlement;

internal sealed class Payment
{
    public long Id { get; set; }
    public int CooperativeId { get; set; }
    public long OrderId { get; set; }
    public long? OrderLineId { get; set; }
    public string Kind { get; set; } = "";
    public string Method { get; set; } = "";
    public decimal Amount { get; set; }
    public string Reference { get; set; } = "";
    public int RecordedBy { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public DateTime RecordedAtUtc { get; set; }
}

// The invoice and balance at issue are immutable even after cash movements change the current balance.
internal sealed class Receipt
{
    public long Id { get; set; }
    public long OrderId { get; set; }
    public int IssuedBy { get; set; }
    public DateTime IssuedAtUtc { get; set; }
    public decimal ProduceTotal { get; set; }
    public decimal FreightTotal { get; set; }
    public decimal StorageTotal { get; set; }
    public decimal InvoiceTotal { get; set; }
    public decimal NetPaidAtIssue { get; set; }
    public decimal DueAtIssue { get; set; }
    public decimal CreditAtIssue { get; set; }
    public List<ReceiptLine> Lines { get; set; } = [];
}

internal sealed class ReceiptLine
{
    public long ReceiptId { get; set; }
    public long OrderLineId { get; set; }
    public long OrderId { get; set; }
    public Receipt? Receipt { get; set; }
    public string FarmLabel { get; set; } = "";
    public long DispatchedG { get; set; }
    public long DeliveredG { get; set; }
    public long AcceptedG { get; set; }
    public string? DiscrepancyNote { get; set; }
    public decimal PricePerKg { get; set; }
    public decimal AcceptedValue { get; set; }
    public decimal FreightShare { get; set; }
    public decimal StorageShare { get; set; }
    public decimal AdvancePaidAtIssue { get; set; }
    public List<Dispute> Disputes { get; set; } = [];
}

internal sealed class Dispute
{
    public long Id { get; set; }
    public long ReceiptId { get; set; }
    public long OrderLineId { get; set; }
    public ReceiptLine? ReceiptLine { get; set; }
    public int OpenedBy { get; set; }
    public DateTime OpenedAtUtc { get; set; }
    public string Reason { get; set; } = "";
    public string Status { get; set; } = "Open";
    public string? Resolution { get; set; }
    public int? ResolvedBy { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }
    public byte[] Version { get; set; } = [];
}

internal sealed class Cancellation
{
    public long OrderId { get; set; }
    public DateTime RecordedAtUtc { get; set; }
    public int RecordedBy { get; set; }
    public decimal RefundableAtCancellation { get; set; }
    public string Reason { get; set; } = "";
}
