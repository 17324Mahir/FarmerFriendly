namespace HarvestBridge.Api.Modules.Sales;

public sealed class SalesPlan
{
    public long Id { get; set; }
    public int CooperativeId { get; set; }
    public int CoordinatorId { get; set; }
    public long TripId { get; set; }
    public int Round { get; set; }
    public string State { get; set; } = "Draft";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ConfirmedAtUtc { get; set; }
    public DateTime? CancelledAtUtc { get; set; }
    public byte[] Version { get; set; } = [];
    public List<PlanRequest> Requests { get; } = [];
}

public sealed class PlanRequest
{
    public long Id { get; set; }
    public long PlanId { get; set; }
    public long RequestId { get; set; }
    public bool IsActive { get; set; } = true;
    public SalesPlan Plan { get; set; } = null!;
    public List<QuoteVersion> Quotes { get; } = [];
}

public sealed class QuoteVersion
{
    public long Id { get; set; }
    public long PlanRequestId { get; set; }
    public int Round { get; set; }
    public int RequestRevision { get; set; }
    public long TripId { get; set; }
    public long FareOfferId { get; set; }
    public int BuyerId { get; set; }
    public string Destination { get; set; } = "";
    public DateTime DeliveryStartUtc { get; set; }
    public DateTime DeliveryEndUtc { get; set; }
    public string TripDestination { get; set; } = "";
    public DateTime PickupFromUtc { get; set; }
    public DateTime PickupToUtc { get; set; }
    public DateTime DeliverFromUtc { get; set; }
    public DateTime DeliverToUtc { get; set; }
    public int IssuedBy { get; set; }
    public DateTime IssuedAtUtc { get; set; }
    public PlanRequest PlanRequest { get; set; } = null!;
    public List<QuoteLine> Lines { get; } = [];
    public QuoteAcceptance? Acceptance { get; set; }
}

public sealed class QuoteLine
{
    public long Id { get; set; }
    public long QuoteVersionId { get; set; }
    public long LotId { get; set; }
    public int OfferRevision { get; set; }
    public int FarmerId { get; set; }
    public string FarmLabel { get; set; } = "";
    public long CropId { get; set; }
    public long GradeId { get; set; }
    public string PickupPoint { get; set; } = "";
    public DateTime PickupStartUtc { get; set; }
    public DateTime PickupEndUtc { get; set; }
    public string? PackingDetails { get; set; }
    public long NetG { get; set; }
    public long GrossG { get; set; }
    public int Crates { get; set; }
    public decimal PricePerKgBdt { get; set; }
    public string TermCode { get; set; } = "";
    public decimal? ProduceAdvancePct { get; set; }
    public decimal ProduceValueBdt { get; set; }
    public decimal FreightShareBdt { get; set; }
    public decimal StorageFeeBdt { get; set; }
    public decimal AdvanceDueBdt { get; set; }
    public List<QuoteStorageDay> StorageDays { get; } = [];
}

public sealed class QuoteStorageDay
{
    public long Id { get; set; }
    public long QuoteLineId { get; set; }
    public long BayDayId { get; set; }
    public long BayId { get; set; }
    public DateOnly Date { get; set; }
    public long ProfileId { get; set; }
    public int ProfileRevision { get; set; }
    public long GrossG { get; set; }
    public int Crates { get; set; }
    public decimal FeeBdt { get; set; }
}

public sealed class QuoteAcceptance
{
    public long QuoteVersionId { get; set; }
    public int AcceptedBy { get; set; }
    public DateTime AcceptedAtUtc { get; set; }
}

public sealed class SalesOrder
{
    public long Id { get; set; }
    public long PlanId { get; set; }
    public long PlanRequestId { get; set; }
    public long RequestId { get; set; }
    public long QuoteVersionId { get; set; }
    public int BuyerId { get; set; }
    public DateTime ConfirmedAtUtc { get; set; }
    public SalesPlan Plan { get; set; } = null!;
    public QuoteVersion QuoteVersion { get; set; } = null!;
    public List<OrderLine> Lines { get; } = [];
}

public sealed class OrderLine
{
    public long Id { get; set; }
    public long OrderId { get; set; }
    public long QuoteVersionId { get; set; }
    public long QuoteLineId { get; set; }
    public QuoteLine QuoteLine { get; set; } = null!;
}

public sealed class PlanEvent
{
    public long Id { get; set; }
    public long PlanId { get; set; }
    public int ActorId { get; set; }
    public string Kind { get; set; } = "";
    public DateTime AtUtc { get; set; }
    public string? Reason { get; set; }
    public string? Action { get; set; }
    public long? EvidenceOrderLineId { get; set; }
    public string? EvidenceKind { get; set; }
}

public sealed class CommandResult
{
    public long Id { get; set; }
    public int CooperativeId { get; set; }
    public Guid SubmissionKey { get; set; }
    public int ActorId { get; set; }
    public string Operation { get; set; } = "";
    public long? TargetId { get; set; }
    public byte[] RequestHash { get; set; } = [];
    public string ResultJson { get; set; } = "";
    public DateTime CommittedAtUtc { get; set; }
}
