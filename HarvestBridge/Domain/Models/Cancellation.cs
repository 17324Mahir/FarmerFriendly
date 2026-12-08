namespace HarvestBridge.Domain.Models
{
    // Financial closeout for an order cancelled before dispatch.
    public class Cancellation
    {
        public long OrderId { get; set; }                     // Primary key, also the order's ID

        public DateTime RecordedAtUtc { get; set; }

        public int RecordedBy { get; set; }                   // Coordinator

        public decimal RefundableAtCancellation { get; set; } // Money paid that can be refunded

        public string Reason { get; set; } = "";
    }
}