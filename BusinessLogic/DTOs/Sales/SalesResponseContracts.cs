namespace HarvestBridge.BLL.DTOs.Sales;

public sealed record ClaimRequestResponse(long RequestId, int Revision, int? CoordinatorId);
public sealed record PlanResponse(long PlanId, long TripId, int Round, string State);
public sealed record PlanSummaryResponse(long PlanId, long TripId, int Round, string State, string Etag);
public sealed record PlansPageResponse(IReadOnlyList<PlanSummaryResponse> Items, string? NextCursor);
public sealed record PlanRequestResponse(long RequestId, long? QuoteVersionId, bool Accepted);
public sealed record PlanDetailsResponse(long PlanId, long TripId, int Round, string State,
    IReadOnlyList<PlanRequestResponse> Requests);
public sealed record QuoteHistoryResponse(IReadOnlyList<QuoteVersionResponse> Items, string? NextCursor);
public sealed record QuoteAcceptedResponse(long QuoteVersionId, DateTime AcceptedAtUtc);
public sealed record IssuedQuoteResponse(long RequestId, long QuoteVersionId);
public sealed record QuotesIssuedResponse(long PlanId, int Round, IReadOnlyList<IssuedQuoteResponse> Quotes);
public sealed record QuoteStorageDayResponse(long BayDayId, long BayId, DateOnly Date, long ProfileId,
    int ProfileRevision, long GrossG, int Crates, decimal FeeBdt);
public sealed record QuoteLineResponse(long QuoteLineId, long LotId, int FarmerId, string FarmLabel,
    long CropId, long GradeId, string PickupPoint, DateTime PickupStartUtc, DateTime PickupEndUtc,
    string? PackingDetails, long NetG, long GrossG, int Crates, decimal PricePerKgBdt, string TermCode,
    decimal? ProduceAdvancePct, decimal ProduceValueBdt, decimal FreightShareBdt, decimal StorageFeeBdt,
    decimal AdvanceDueBdt, IReadOnlyList<QuoteStorageDayResponse> StorageDays);
public sealed record QuoteVersionResponse(long QuoteVersionId, long RequestId, long PlanId, int Round,
    int BuyerId, int RequestRevision, long TripId, long FareOfferId, string Destination,
    DateTime DeliveryStartUtc, DateTime DeliveryEndUtc, string TripDestination,
    DateTime PickupFromUtc, DateTime PickupToUtc, DateTime DeliverFromUtc, DateTime DeliverToUtc,
    DateTime IssuedAtUtc, bool Accepted, DateTime? AcceptedAtUtc, IReadOnlyList<QuoteLineResponse> Lines,
    decimal ProduceValueBdt, decimal FreightShareBdt, decimal StorageFeeBdt, decimal DueNowBdt,
    decimal TotalBdt, decimal ExpectedDeliveryBalanceBdt);
public sealed record ConfirmedOrderResponse(long RequestId, long OrderId);
public sealed record PlanConfirmedResponse(long PlanId, int Round, IReadOnlyList<ConfirmedOrderResponse> Orders);
public sealed record PlanReleasedResourcesResponse(long NetG, long TripGrossG, int TripCrates,
    decimal FreightBdt, long BayDayGrossG, int BayDayCrates);
public sealed record PlanCancelledResponse(long PlanId, string State,
    PlanReleasedResourcesResponse Released, IReadOnlyList<long> OutstandingCustodyIds);
public sealed record PlanResolutionResponse(long PlanId, long EventId, string State, DateTime AtUtc);
public sealed record SalesOrderResponse(long OrderId, long PlanId, long RequestId, int BuyerId,
    long QuoteVersionId, DateTime ConfirmedAtUtc, string State);
public sealed record OrdersPageResponse(IReadOnlyList<SalesOrderResponse> Items, string? NextCursor);
public sealed record OrderStorageDayResponse(long BayDayId, long BayId, DateOnly Date,
    long ProfileId, int ProfileRevision, long GrossG, int Crates, decimal FeeBdt);
public sealed record OrderLineResponse(long OrderLineId, long QuoteLineId, long LotId, int FarmerId,
    string FarmLabel, long CropId, long GradeId, string PickupPoint, DateTime PickupStartUtc,
    DateTime PickupEndUtc, string? PackingDetails, long NetG, long GrossG, int Crates,
    string TermCode, decimal? ProduceAdvancePct, decimal PricePerKgBdt, decimal ProduceValueBdt,
    decimal FreightShareBdt, decimal StorageFeeBdt, decimal AdvanceDueBdt,
    IReadOnlyList<OrderStorageDayResponse> StorageDays);
public sealed record OrderSettlementResponse(bool ReceiptIssued, decimal AdvancesPaidBdt,
    decimal? BalanceDueBdt, decimal RefundableCreditBdt);
public sealed record OrderMilestoneResponse(long OrderLineId, string Kind, DateTime AtUtc);
public sealed record OrderDetailsResponse(long OrderId, long PlanId, long RequestId, int BuyerId,
    long QuoteVersionId, string State, DateTime ConfirmedAtUtc, int Round, long TripId,
    long FareOfferId, string Destination, DateTime DeliveryStartUtc, DateTime DeliveryEndUtc,
    string TripDestination, DateTime PickupFromUtc, DateTime PickupToUtc, DateTime DeliverFromUtc,
    DateTime DeliverToUtc, IReadOnlyList<OrderLineResponse> Lines, OrderSettlementResponse Settlement,
    IReadOnlyList<OrderMilestoneResponse> Milestones);
public sealed record OrderMilestonesResponse(long OrderId, IReadOnlyList<OrderMilestoneResponse> Items);
