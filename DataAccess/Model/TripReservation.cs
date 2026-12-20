namespace HarvestBridge.DAL.Model;

public sealed class TripReservation
{
    public long Id { get; set; }

    public long TripId { get; set; }

    public long OrderLineId { get; set; }

    public long FareOfferId { get; set; }

    public long GrossG { get; set; }

    public int Crates { get; set; }

    public decimal FreightShareBdt { get; set; }

    public string State { get; set; } = "Held";

    public byte[] Version { get; set; } = Array.Empty<byte>();
}