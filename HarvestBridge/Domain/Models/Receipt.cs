namespace HarvestBridge.Domain.Models
{
    // Frozen order-level invoice and balance at the moment of receiving.
    public class Receipt
    {
        public long Id { get; set; }

        public long OrderId { get; set; }

        public int IssuedBy { get; set; }          // Buyer who submitted receiving

        public DateTime IssuedAtUtc { get; set; }

        public decimal ProduceTotal { get; set; }  // Accepted produce value

        public decimal FreightTotal { get; set; }

        public decimal StorageTotal { get; set; }

        public decimal InvoiceTotal { get; set; }  // Produce + freight + storage

        public decimal NetPaidAtIssue { get; set; }

        public decimal DueAtIssue { get; set; }    // Buyer still owes

        public decimal CreditAtIssue { get; set; } // Buyer overpaid

        public List<ReceiptLine> Lines { get; set; } = new();   // One receipt has many lines
    }
}