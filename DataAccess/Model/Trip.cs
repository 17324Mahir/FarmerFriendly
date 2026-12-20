namespace HarvestBridge.DAL.Model;

public sealed class Trip
{
    public long Id { get; set; }

    public long VehicleId { get; set; }

    public int CoordinatorId { get; set; }

    public int? DriverId { get; set; }

    public int DriverAssignmentRevision { get; set; } = 1;

    public string Destination { get; set; } = "";

    public DateTime PickupFromUtc { get; set; }

    public DateTime PickupToUtc { get; set; }

    public DateTime DeliverFromUtc { get; set; }

    public DateTime DeliverToUtc { get; set; }

    public long MaxGrossG { get; set; }

    public int MaxCrates { get; set; }

    public long UsedGrossG { get; set; }

    public int UsedCrates { get; set; }

    public decimal FareBudgetBdt { get; set; }

    public decimal CommittedFareBdt { get; set; }

    public string Status { get; set; } = "Open";

    public DateTime? DispatchedAtUtc { get; set; }

    public DateTime? CompletedAtUtc { get; set; }

    public DateTime? CancelledAtUtc { get; set; }

    public string? CancellationReason { get; set; }

    public byte[] Version { get; set; } = Array.Empty<byte>();
}