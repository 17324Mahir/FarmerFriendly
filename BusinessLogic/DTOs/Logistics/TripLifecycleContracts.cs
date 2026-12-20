namespace HarvestBridge.BLL.DTOs.Logistics;

public sealed class TripDispositionDto
{
    public long PlanId { get; set; }
    public string Disposition { get; set; } = "";
}

public sealed class CancelTripDto
{
    public string Reason { get; set; } = "";
    public TripDispositionDto[] Dispositions { get; set; } = [];
}
