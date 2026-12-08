using HarvestBridge.Domain.Models;

namespace HarvestBridge.Application.Services
{
    // Money position of one order, built by SettlementService.
    public class SettlementSummary
    {
        public long OrderId { get; set; }
        public string Stage { get; set; } = "";            // AwaitingReceipt, CancelPending, ReceiptIssued, Cancelled
        public List<SettlementLine> Lines { get; set; } = new();

        public long? ReceiptId { get; set; }
        public decimal? InvoiceTotal { get; set; }         // Null before receipt

        public decimal TotalPaidIn { get; set; }           // Advances + delivery payments
        public decimal TotalRefunded { get; set; }

        public decimal? Due { get; set; }                  // Null before receipt or cancellation
        public decimal? Credit { get; set; }

        public List<Payment>? Payments { get; set; }       // Coordinator only
    }

    // Advance position of one order line.
    public class SettlementLine
    {
        public long OrderLineId { get; set; }
        public string FarmLabel { get; set; } = "";
        public string PaymentTerm { get; set; } = "";
        public decimal AdvanceRequired { get; set; }
        public decimal AdvancePaid { get; set; }
        public decimal AdvanceOutstanding { get; set; }
    }
}