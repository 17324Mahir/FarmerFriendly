using System.ComponentModel.DataAnnotations;

namespace HarvestBridge.Presentation.Dtos
{
    // Body of POST /orders/{orderId}/receipts
    public class CreateReceiptRequest
    {
        [Required]
        [MinLength(1)]
        public List<ReceiptLineRequest> Lines { get; set; } = new();
    }

    // What the buyer reports for one order line (grams as strings).
    public class ReceiptLineRequest
    {
        [Required]
        [RegularExpression(@"^\d+$", ErrorMessage = "OrderLineId must be a number.")]
        public string OrderLineId { get; set; } = "";

        [Required]
        [RegularExpression(@"^\d{1,15}$", ErrorMessage = "DeliveredG must be whole grams.")]
        public string DeliveredG { get; set; } = "";

        [Required]
        [RegularExpression(@"^\d{1,15}$", ErrorMessage = "AcceptedG must be whole grams.")]
        public string AcceptedG { get; set; } = "";

        [StringLength(500)]
        public string? DiscrepancyNote { get; set; }   // Required when short or rejected
    }
}