namespace HarvestBridge.DAL.Model;

public sealed class BayDay
{
    public long Id { get; set; }

    public long BayId { get; set; }

    public DateOnly LocalDate { get; set; }

    public long ProfileId { get; set; }

    public long MaxGrossG { get; set; }

    public int MaxCrates { get; set; }

    public long UsedGrossG { get; set; }

    public int UsedCrates { get; set; }

    public byte[] Version { get; set; } = Array.Empty<byte>();
}