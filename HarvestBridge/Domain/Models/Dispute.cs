using HarvestBridge.Domain.Enums;

namespace HarvestBridge.Domain.Models
{
    // A buyer's complaint about one received line, and its resolution.
    public class Dispute
    {
        public long Id { get; set; }

        // Points to one ReceiptLine (composite key)
        public long ReceiptId { get; set; }
        public long OrderLineId { get; set; }

        public ReceiptLine? ReceiptLine { get; set; }   // Navigation to the line

        public int OpenedBy { get; set; }               // Buyer
        public DateTime OpenedAtUtc { get; set; }
        public string Reason { get; set; } = "";

        public DisputeStatus Status { get; set; } = DisputeStatus.Open;

        // Filled only when resolved
        public string? Resolution { get; set; }
        public int? ResolvedBy { get; set; }            // Coordinator
        public DateTime? ResolvedAtUtc { get; set; }

        public byte[] Version { get; set; } = Array.Empty<byte>();  // rowversion, used as ETag
    }
}