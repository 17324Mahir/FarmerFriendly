using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.BLL.DTOs.Tracking;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Tracking;

public interface ITrackingService
{
    Task<PageDto<DriverTripDto>> DriverTripsAsync(
        CurrentActor actor, string? cursor, CancellationToken ct);

    Task<CommandResponse> StartAsync(
        long tripId, CurrentActor actor,
        IReadOnlyList<string?> submission, CancellationToken ct);

    Task<CommandResponse> EndAsync(
        long sessionId, CurrentActor actor,
        IReadOnlyList<string?> submission, CancellationToken ct);

    Task<CommandResponse> FixAsync(
        long sessionId, TrackingFixDto input,
        CurrentActor actor, CancellationToken ct);

    Task<object> LatestAsync(
        long tripId, CurrentActor actor, CancellationToken ct);
}