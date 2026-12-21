namespace HarvestBridge.DAL.Model;

public sealed class StorageBay
{
    public long Id { get; set; }

    public long ProviderId { get; set; }

    public string ProviderKind { get; private set; } = "Storage";

    public string Code { get; set; } = "";

    public string Location { get; set; } = "";

    public bool IsActive { get; set; } = true;

    public byte[] Version { get; set; } = Array.Empty<byte>();
}