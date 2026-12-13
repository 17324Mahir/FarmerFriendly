namespace HarvestBridge.BLL.Services.Sales.Planning;

public sealed record RequestFacts(long Id, int CooperativeId, int BuyerId, int? AssignedCoordinatorId,
    long CropId, long GradeId, long RequestedG, string Destination, DateTime DeliveryStartUtc,
    DateTime DeliveryEndUtc, DateOnly? StorageFrom, DateOnly? StorageUntil, string Status,
    int Revision, byte[] Version);

public sealed record LotFacts(long Id, int CooperativeId, int FarmerId, string FarmLabel, long CropId,
    long GradeId, long AvailableG, decimal PricePerKgBdt, string TermCode, decimal? ProduceAdvancePct,
    string PickupPoint, DateTime PickupStartUtc, DateTime PickupEndUtc, string PublicationState,
    int OfferRevision, string? PackingDetails = null);

public sealed record TripFacts(long Id, int CooperativeId, int CoordinatorId, string Destination,
    DateTime PickupFromUtc, DateTime PickupToUtc, DateTime DeliverFromUtc, DateTime DeliverToUtc,
    long FreeGrossG, int FreeCrates, decimal RemainingFareBdt, string Status);

public sealed record FareFacts(long Id, long PlanId, long TripId, decimal AmountBdt);

public sealed record BayDayFacts(long Id, int CooperativeId, long BayId, DateOnly LocalDate,
    long ProfileId, int ProfileVersion, long FreeGrossG, int FreeCrates, bool Eligible);

// Adapters use scope.Db and the caller's transaction. A claim must conditionally update
// the open, unassigned request at expectedVersion and return the persisted revision and rowversion.
public interface ISalesMarketplace
{
    Task<RequestFacts?> RequestAsync(SalesScope scope, long id, CancellationToken ct);
    Task<LotFacts?> LotAsync(SalesScope scope, long id, CancellationToken ct);
    Task<RequestFacts> ClaimAsync(SalesScope scope, long id, int cooperativeId, int coordinatorId,
        byte[] expectedVersion, CancellationToken ct);
}

public interface ISalesLogistics
{
    Task<TripFacts?> TripAsync(SalesScope scope, long id, CancellationToken ct);
    Task<FareFacts?> LatestFareAsync(SalesScope scope, long planId, long tripId, CancellationToken ct);

    // Eligibility includes bay/provider status and the owning module's crop/packing profile check.
    Task<BayDayFacts?> BayDayAsync(SalesScope scope, long id, LotFacts lot, CancellationToken ct);
}
