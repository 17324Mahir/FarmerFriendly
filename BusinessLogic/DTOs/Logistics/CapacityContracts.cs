
namespace HarvestBridge.BLL.DTOs.Logistics;

public sealed record VehicleInput(long ProviderId, string Registration, long RatedGrossG, int RatedCrates);

public sealed record StorageProfileInput(long ProviderId, long CropId, string ProfileCode,
    string FactoryKind, int ExpectedRevision = 0);

public sealed record TripInput(long VehicleId, string Destination, DateTime PickupFromUtc,
    DateTime PickupToUtc, DateTime DeliverFromUtc, DateTime DeliverToUtc,
    long MaxGrossG, int MaxCrates, decimal FareBudgetBdt, int? DriverId = null);

public sealed record FareOfferInput(long PlanId, int ExpectedRevision, decimal AmountBdt);

public sealed record StorageBayInput(string Code, string Location, long? ProviderId = null, bool IsActive = true);

public sealed record BayDayInput(long ProfileId, long MaxGrossG, int MaxCrates);

public sealed class TripQueryDto
{
    public string? Cursor { get; set; }
    public string? Destination { get; set; }
    public string? DeliverFromUtc { get; set; }
    public string? DeliverToUtc { get; set; }
    public long? GrossG { get; set; }
    public int? Crates { get; set; }
}

public sealed class BayQueryDto
{
    public string? Cursor { get; set; }
    public string? From { get; set; }
    public string? Until { get; set; }
    public long? ProfileId { get; set; }
    public long? GrossG { get; set; }
    public int? Crates { get; set; }
}

public sealed record TripView(long TripId, long VehicleId, int CoordinatorId, int? DriverId,
    int DriverAssignmentRevision, string Destination, DateTime PickupFromUtc, DateTime PickupToUtc,
    DateTime DeliverFromUtc, DateTime DeliverToUtc, long MaxGrossG, int MaxCrates,
    long FreeGrossG, int FreeCrates, decimal FareBudgetBdt, decimal CommittedFareBdt,
    string Status, string Etag, IReadOnlyList<long> PlanIds);

public sealed record BayDayView(long BayDayId, DateOnly LocalDate, long ProfileId, string ProfileCode,
    long MaxGrossG, int MaxCrates, long FreeGrossG, int FreeCrates, string Etag);

public sealed record StorageBayView(long BayId, long ProviderId, string Code, string Location,
    bool IsActive, string Etag, IReadOnlyList<BayDayView> Days);

public sealed record HandlingLineView(long OrderLineId, string PickupPoint, long NetG, long GrossG,
    int Crates, string State, bool CanReturn, long? ProfileId, string? ProfileCode,
    IReadOnlyList<string> Checklist, DateOnly? StorageFrom, DateOnly? StorageUntil);

public sealed record FareRequestView(long PlanId, string State, int Round, int Revision,
    long? FareOfferId, decimal? AmountBdt, string Destination, DateTime PickupFromUtc,
    DateTime PickupToUtc, DateTime? RequestedDeliveryFromUtc, DateTime? RequestedDeliveryToUtc,
    long RequestedNetG, long? QuotedGrossG, int? QuotedCrates);
