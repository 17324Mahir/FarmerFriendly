namespace HarvestBridge.DAL.Model;

public sealed class StorageProfile
{
    public long Id { get; set; }

    public long ProviderId { get; set; }

    public string ProviderKind { get; private set; } = "Storage";

    public long CropId { get; set; }

    public string ProfileCode { get; set; } = "";

    public int Revision { get; set; } = 1;

    public string FactoryKind { get; set; } = "";
}