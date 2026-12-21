namespace HarvestBridge.DAL.Model;

public sealed class FareOffer
{
    public long Id { get; set; }

    public long TripId { get; set; }

    public long PlanId { get; set; }

    public int Revision { get; set; } = 1;

    public decimal AmountBdt { get; set; }

    public int ApprovedBy { get; set; }

    public DateTime ApprovedAtUtc { get; set; }
}