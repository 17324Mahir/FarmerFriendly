namespace HarvestBridge.DAL.Model;

public sealed class HandlingEvent
{
    public long Id { get; set; }

    public long OrderLineId { get; set; }

    public string Kind { get; set; } = "";

    public int ActorId { get; set; }

    public DateTime AtUtc { get; set; }

    public long? DispatchedNetG { get; set; }

    public long? ProfileId { get; set; }

    public string? ChecklistEvidence { get; set; }
}