using HarvestBridge.Domain.Enums;

namespace HarvestBridge.Domain.Models
{
    public class Payment
    {
        public long Id { get; set; }

        public int CooperativeId { get; set; }

        public long OrderId { get; set; }

        public long? OrderLineId { get; set; }      

        public PaymentKind Kind { get; set; }

        public PaymentMethod Method { get; set; }

        public decimal Amount { get; set; }

        public string Reference { get; set; } = ""; 

        public int RecordedBy { get; set; }      

        public DateTime OccurredAtUtc { get; set; } 

        public DateTime RecordedAtUtc { get; set; } 
    }
}