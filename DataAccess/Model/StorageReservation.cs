namespace HarvestBridge.DAL.Model;

public sealed class StorageReservation
{
    public long Id { get; set; }

    public long OrderLineId { get; set; }

    public long BayDayId { get; set; }

    public long ProfileId { get; set; }

    public long GrossG { get; set; }

    public int Crates { get; set; }

    public string State { get; set; } = "Held";

    public byte[] Version { get; set; } = Array.Empty<byte>();
}