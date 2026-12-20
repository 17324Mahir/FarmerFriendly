namespace HarvestBridge.DAL.Model;

public sealed class TrackingSession
{
    public long Id { get; set; }

    public long TripId { get; set; }

    public int DriverId { get; set; }

    public int DriverAssignmentRevision { get; set; }

    public DateTime StartedAtUtc { get; set; }

    public DateTime? EndedAtUtc { get; set; }

    public string? EndReason { get; set; }

    public byte[] Version { get; set; } = Array.Empty<byte>();
}