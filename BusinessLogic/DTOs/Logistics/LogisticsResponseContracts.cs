namespace HarvestBridge.BLL.DTOs.Logistics;

public sealed record ProviderSummaryResponse(long ProviderId, string Name, string Kind);
public sealed record ProvidersPageResponse(IReadOnlyList<ProviderSummaryResponse> Items, string? NextCursor);
public sealed record DriverOptionResponse(int Id, string DisplayName);
public sealed record VehicleResponse(long VehicleId, long ProviderId, string Registration,
    long RatedGrossG, int RatedCrates);
public sealed record VehicleCreatedResponse(long VehicleId, long ProviderId, string Registration,
    long RatedGrossG, int RatedCrates, string Etag);
public sealed record StorageProfileResponse(long ProfileId, long ProviderId, long CropId,
    string ProfileCode, int Revision, string FactoryKind, IReadOnlyList<string> Checklist);
public sealed record StorageProfileCreatedResponse(long ProfileId, long ProviderId, long CropId,
    string ProfileCode, int Revision, string FactoryKind, IReadOnlyList<string> Checklist);
public sealed record FareOfferCreatedResponse(long FareOfferId, long TripId, long PlanId,
    int Revision, decimal AmountBdt, DateTime ApprovedAtUtc);
public sealed record TripTransitionResponse(long TripId, string Status, DateTime? AtUtc,
    IReadOnlyList<long> PlanIds, string Etag);
public sealed record HandlingEventResponse(long EventId, long OrderLineId, string Kind, DateTime AtUtc);
