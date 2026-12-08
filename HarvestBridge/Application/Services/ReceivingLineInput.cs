namespace HarvestBridge.Application.Services
{
    // One buyer-reported line, already converted from strings.
    public class ReceivingLineInput
    {
        public long OrderLineId { get; set; }
        public long DeliveredG { get; set; }
        public long AcceptedG { get; set; }
        public string? DiscrepancyNote { get; set; }
    }
}