
using HarvestBridge.BLL.DTOs.Logistics;
using HarvestBridge.BLL.DTOs.Marketplace;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Logistics;

public interface ILogisticsCapacityService
{
    Task<object> ProvidersAsync(CurrentActor actor, CancellationToken ct);

    Task<PageDto<DriverOptionResponse>> DriversAsync(
        CurrentActor actor, long? providerId, string? cursor, CancellationToken ct);

    Task<object> VehiclesAsync(
        CurrentActor actor, long? providerId, string? cursor, CancellationToken ct);

    Task<object> ProfilesAsync(
        CurrentActor actor, long? providerId, long? cropId, string? cursor, CancellationToken ct);

    Task<CommandResponse> CreateVehicleAsync(
        VehicleInput input, CurrentActor actor,
        IReadOnlyList<string?> keys, CancellationToken ct);

    Task<CommandResponse> CreateProfileAsync(
        StorageProfileInput input, CurrentActor actor,
        IReadOnlyList<string?> keys, CancellationToken ct);

    Task<object> TripsAsync(TripQueryDto query, CurrentActor actor, CancellationToken ct);

    Task<CommandResponse> TripAsync(
        long id, CurrentActor actor, CancellationToken ct);

    Task<CommandResponse> CreateTripAsync(
        TripInput input, CurrentActor actor,
        IReadOnlyList<string?> keys, CancellationToken ct);

    Task<CommandResponse> EditTripAsync(
        long id, TripInput input, CurrentActor actor,
        IReadOnlyList<string?> keys, IReadOnlyList<string?> tags,
        CancellationToken ct);

    Task<object> FareRequestsAsync(
        long id, CurrentActor actor, string? cursor, CancellationToken ct);

    Task<CommandResponse> ApproveFareAsync(
        long id, FareOfferInput input, CurrentActor actor,
        IReadOnlyList<string?> keys, CancellationToken ct);

    Task<object> ManifestAsync(
        long id, CurrentActor actor, string? cursor, CancellationToken ct);

    Task<object> BaysAsync(
        BayQueryDto query, CurrentActor actor, CancellationToken ct);

    Task<CommandResponse> CreateBayAsync(
        StorageBayInput input, CurrentActor actor,
        IReadOnlyList<string?> keys, CancellationToken ct);

    Task<CommandResponse> EditBayAsync(
        long id, StorageBayInput input, CurrentActor actor,
        IReadOnlyList<string?> keys, IReadOnlyList<string?> tags,
        CancellationToken ct);

    Task<CommandResponse> PutDayAsync(
        long id, DateOnly date, BayDayInput input, CurrentActor actor,
        IReadOnlyList<string?> keys, IReadOnlyList<string?> tags,
        IReadOnlyList<string?> noneMatch, CancellationToken ct);

    Task<object> ArrivalsAsync(
        long id, CurrentActor actor, string? cursor, CancellationToken ct);
}
