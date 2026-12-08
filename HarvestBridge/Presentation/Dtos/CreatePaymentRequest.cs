using System.ComponentModel.DataAnnotations;
using HarvestBridge.Domain.Enums;

namespace HarvestBridge.Presentation.Dtos
{
    // Body of POST /orders/{orderId}/payments
    public class CreatePaymentRequest
    {
        [Required]
        public PaymentKind? Kind { get; set; }          // Advance, Delivery or Refund

        [Required]
        public PaymentMethod? Method { get; set; }      // Cash or Transfer

        [Required]
        [StringLength(100)]
        public string Reference { get; set; } = "";     // Voucher or transfer reference

        // Money as a string, e.g. "4500.00" (max 2 decimals)
        [Required]
        [RegularExpression(@"^\d{1,17}(\.\d{1,2})?$", ErrorMessage = "Amount must be a number with up to 2 decimals.")]
        public string Amount { get; set; } = "";

        [Required]
        public DateTime? OccurredAtUtc { get; set; }    // When the money moved, UTC with Z

        // Only for Advance; bigint ID as string, e.g. "2"
        [RegularExpression(@"^\d+$", ErrorMessage = "OrderLineId must be a number.")]
        public string? OrderLineId { get; set; }
    }
}