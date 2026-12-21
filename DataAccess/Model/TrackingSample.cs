namespace HarvestBridge.DAL.Model;

public sealed class TrackingSample
{
    public long Id { get; set; }

    public long SessionId { get; set; }

    public Guid SampleId { get; set; }

    public DateTime CapturedAtUtc { get; set; }

    public DateTime ReceivedAtUtc { get; set; }

    public decimal Latitude { get; set; }

    public decimal Longitude { get; set; }

    public decimal AccuracyM { get; set; }
}