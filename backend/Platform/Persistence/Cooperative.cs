namespace HarvestBridge.Api.Platform.Persistence;

public sealed class Cooperative
{
    public const int PilotId = 1;

    public int Id { get; init; }
    public required string Name { get; init; }
    public required string TimeZoneId { get; init; }
    public required string Currency { get; init; }
}
