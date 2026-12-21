
namespace HarvestBridge.DAL.Model;

public sealed class Provider
{
    public long Id { get; set; }

    public int CooperativeId { get; set; } = Cooperative.PilotId;

    public string Kind { get; set; } = "";

    public string Name { get; set; } = "";

    public bool IsActive { get; set; } = true;
}
