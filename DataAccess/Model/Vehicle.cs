namespace HarvestBridge.DAL.Model;

public sealed class Vehicle
{
    public long Id { get; set; }

    public long ProviderId { get; set; }

    public string ProviderKind { get; private set; } = "Transport";

    public string Registration { get; set; } = "";

    public long RatedGrossG { get; set; }

    public int RatedCrates { get; set; }

    public byte[] Version { get; set; } = Array.Empty<byte>();
}