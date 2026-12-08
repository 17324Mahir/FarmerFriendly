using HarvestBridge.Domain.Enums;

namespace HarvestBridge.Presentation.Dtos
{
    // What the API returns for one payment
    public class PaymentResponse
    {
        public string Id { get; set; } = "";
        public string OrderId { get; set; } = "";
        public string? OrderLineId { get; set; }
        public PaymentKind Kind { get; set; }
        public PaymentMethod Method { get; set; }
        public string Amount { get; set; } = "";        // e.g. "4500.00"
        public string Reference { get; set; } = "";
        public int RecordedBy { get; set; }
        public DateTime OccurredAtUtc { get; set; }
        public DateTime RecordedAtUtc { get; set; }
    }
}