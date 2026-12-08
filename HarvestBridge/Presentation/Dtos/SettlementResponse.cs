namespace HarvestBridge.Presentation.Dtos
{
    // Response of GET /orders/{orderId}/settlement
    public class SettlementResponse
    {
        public string OrderId { get; set; } = "";
        public string Stage { get; set; } = "";
        public List<SettlementLineResponse> Lines { get; set; } = new();
        public string? ReceiptId { get; set; }
        public string? InvoiceTotal { get; set; }
        public string TotalPaidIn { get; set; } = "";
        public string TotalRefunded { get; set; } = "";
        public string? Due { get; set; }
        public string? Credit { get; set; }
        public List<PaymentResponse>? Payments { get; set; }   // Null for buyer
    }

    public class SettlementLineResponse
    {
        public string OrderLineId { get; set; } = "";
        public string FarmLabel { get; set; } = "";
        public string PaymentTerm { get; set; } = "";
        public string AdvanceRequired { get; set; } = "";
        public string AdvancePaid { get; set; } = "";
        public string AdvanceOutstanding { get; set; } = "";
    }
}