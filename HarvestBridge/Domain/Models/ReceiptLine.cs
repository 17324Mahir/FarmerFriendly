namespace HarvestBridge.Domain.Models
{
    // Frozen receiving result and money for one order line.
    public class ReceiptLine
    {
        // Composite primary key: (ReceiptId, OrderLineId)
        public long ReceiptId { get; set; }
        public long OrderLineId { get; set; }

        public long OrderId { get; set; }

        public Receipt? Receipt { get; set; }        // Navigation to the parent receipt

        public string FarmLabel { get; set; } = "";  // Copied at issue so a rename cannot change it

        public long DispatchedG { get; set; }        // Sent by truck
        public long DeliveredG { get; set; }         // Arrived at buyer
        public long AcceptedG { get; set; }          // Buyer accepted

        public string? DiscrepancyNote { get; set; } // Needed when short or rejected

        public decimal PricePerKg { get; set; }
        public decimal AcceptedValue { get; set; }   // AcceptedG x price / 1000
        public decimal FreightShare { get; set; }
        public decimal StorageShare { get; set; }
        public decimal AdvancePaidAtIssue { get; set; }

        public List<Dispute> Disputes { get; set; } = new();   // One line can have many disputes over time
    }

}