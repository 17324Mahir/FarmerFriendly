using System.ComponentModel.DataAnnotations;

namespace HarvestBridge.Presentation.Dtos
{
    public class CancelOrderRequest
    {
        [Required]
        [StringLength(500)]
        public string Reason { get; set; } = "";
    }

    public class CancellationResponse
    {
        public string OrderId { get; set; } = "";
        public DateTime RecordedAtUtc { get; set; }
        public int RecordedBy { get; set; }
        public string RefundableAtCancellation { get; set; } = "";
        public string Reason { get; set; } = "";
    }
}