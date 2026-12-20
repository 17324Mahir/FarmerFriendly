
using System.ComponentModel.DataAnnotations;

namespace HarvestBridge.BLL.DTOs.Tracking;

public sealed class TrackingFixDto
{
    public Guid SampleId { get; set; }
    public DateTime CapturedAtUtc { get; set; }

    // Numeric coordinates deliberately do not use the global decimal-money converter.
    [Required] public double? Latitude { get; set; }
    [Required] public double? Longitude { get; set; }
    [Required] public double? AccuracyM { get; set; }
}

public sealed class DriverTripDto
{
    public long TripId { get; init; }
    public string Destination { get; init; } = "";
    public string Status { get; init; } = "";
    public DateTime DeliverFromUtc { get; init; }
    public long? SessionId { get; init; }
}

public sealed class TrackingSessionDto
{
    public long SessionId { get; init; }
    public long TripId { get; init; }
    public DateTime StartedAtUtc { get; init; }
    public DateTime? EndedAtUtc { get; init; }
    public string? EndReason { get; init; }
}

public sealed class TrackingFixResultDto
{
    public long SessionId { get; init; }
    public Guid SampleId { get; init; }
    public DateTime ReceivedAtUtc { get; init; }
}

// This DTO is constructed only for an authorized, current, available fix.
// An unavailable response is a separate object containing only available=false.
public sealed class TrackingPositionDto
{
    public bool Available { get; init; } = true;
    public long SessionId { get; init; }
    public DateTime CapturedAtUtc { get; init; }
    public DateTime ReceivedAtUtc { get; init; }
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public double AccuracyM { get; init; }
    public int AgeSeconds { get; init; }
    public bool Stale { get; init; }
}
