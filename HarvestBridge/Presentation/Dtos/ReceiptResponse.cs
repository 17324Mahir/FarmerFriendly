namespace HarvestBridge.Presentation.Dtos
{
    // Saved receipt returned by the API.
    public class ReceiptResponse
    {
        public string Id { get; set; } = "";
        public string OrderId { get; set; } = "";
        public int IssuedBy { get; set; }
        public DateTime IssuedAtUtc { get; set; }
        public string ProduceTotal { get; set; } = "";
        public string FreightTotal { get; set; } = "";
        public string StorageTotal { get; set; } = "";
        public string InvoiceTotal { get; set; } = "";
        public string NetPaidAtIssue { get; set; } = "";
        public string DueAtIssue { get; set; } = "";
        public string CreditAtIssue { get; set; } = "";
        public List<ReceiptLineResponse> Lines { get; set; } = new();
    }

    public class ReceiptLineResponse
    {
        public string OrderLineId { get; set; } = "";
        public string FarmLabel { get; set; } = "";
        public string DispatchedG { get; set; } = "";
        public string DeliveredG { get; set; } = "";
        public string AcceptedG { get; set; } = "";
        public string RejectedG { get; set; } = "";      // Delivered - accepted
        public string ShortG { get; set; } = "";         // Dispatched - delivered
        public string? DiscrepancyNote { get; set; }
        public string PricePerKg { get; set; } = "";
        public string AcceptedValue { get; set; } = "";
        public string FreightShare { get; set; } = "";
        public string StorageShare { get; set; } = "";
        public string AdvancePaidAtIssue { get; set; } = "";
    }
}