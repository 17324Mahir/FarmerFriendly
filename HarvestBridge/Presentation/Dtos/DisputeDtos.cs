using System.ComponentModel.DataAnnotations;
using HarvestBridge.Domain.Enums;

namespace HarvestBridge.Presentation.Dtos
{
    // Body of POST /orders/{orderId}/disputes
    public class CreateDisputeRequest
    {
        [Required]
        [RegularExpression(@"^\d+$", ErrorMessage = "ReceiptId must be a number.")]
        public string ReceiptId { get; set; } = "";

        [Required]
        [RegularExpression(@"^\d+$", ErrorMessage = "OrderLineId must be a number.")]
        public string OrderLineId { get; set; } = "";

        [Required]
        [StringLength(500)]
        public string Reason { get; set; } = "";
    }

    // Body of POST /orders/{orderId}/disputes/{disputeId}/resolve
    public class ResolveDisputeRequest
    {
        [Required]
        [StringLength(500)]
        public string Resolution { get; set; } = "";
    }

    // What the API returns for one dispute
    public class DisputeResponse
    {
        public string Id { get; set; } = "";
        public string ReceiptId { get; set; } = "";
        public string OrderLineId { get; set; } = "";
        public int OpenedBy { get; set; }
        public DateTime OpenedAtUtc { get; set; }
        public string Reason { get; set; } = "";
        public DisputeStatus Status { get; set; }
        public string? Resolution { get; set; }
        public int? ResolvedBy { get; set; }
        public DateTime? ResolvedAtUtc { get; set; }
        public string ETag { get; set; } = "";     // Send back in If-Match to resolve
    }
}