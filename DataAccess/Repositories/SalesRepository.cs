using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace HarvestBridge.DAL.Repositories;

public sealed class SalesRepository(HarvestBridgeDbContext db)
{
    public bool HasTransaction => db.Database.CurrentTransaction is not null;

    public Task<SalesPlan?> LockPlanAsync(long id, CancellationToken ct)
    {
        if (!HasTransaction)
            throw new InvalidOperationException("A plan lock requires an open command transaction.");

        var plans = db.Set<SalesPlan>();
        var query = plans.Where(p => p.Id == id);
        if (db.Database.IsSqlServer())
        {
            var entity = db.Model.FindEntityType(typeof(SalesPlan))!;
            var table = db.GetService<ISqlGenerationHelper>().DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
            // Only the EF-mapped, quoted table name is interpolated. The resource ID is a SQL parameter.
            var statement = $"SELECT * FROM {table} WITH (UPDLOCK,HOLDLOCK) WHERE [Id] = {{0}}";
            query = plans.FromSqlRaw(statement, id);
        }
        return query.SingleOrDefaultAsync(ct);
    }

    public void TouchPlan(SalesPlan plan) => db.Entry(plan).Property(p => p.State).IsModified = true;
    public void Add<T>(T entity) where T : class => db.Set<T>().Add(entity);
    public void AddOrders(IEnumerable<SalesOrder> orders) => db.Set<SalesOrder>().AddRange(orders);
    public Task<int> SaveChangesAsync(CancellationToken ct) => db.SaveChangesAsync(ct);

    public Task<List<SalesPlanSummary>> ListPlansAsync(CurrentActor actor, long after, int count, CancellationToken ct) =>
        db.Set<SalesPlan>().AsNoTracking()
            .Where(p => p.CooperativeId == actor.CooperativeId && p.CoordinatorId == actor.UserId && p.Id > after)
            .OrderBy(p => p.Id).Take(count)
            .Select(p => new SalesPlanSummary(p.Id, p.TripId, p.Round, p.State, p.Version)).ToListAsync(ct);

    public Task<SalesPlan?> ReadPlanAsync(long id, CancellationToken ct) =>
        db.Set<SalesPlan>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);

    public Task<PlanRequestSummary[]> ReadPlanRequestsAsync(SalesPlan plan, CancellationToken ct) =>
        db.Set<PlanRequest>().AsNoTracking().Where(m => m.PlanId == plan.Id && m.IsActive)
            .OrderBy(m => m.RequestId).Select(m => new PlanRequestSummary(m.RequestId,
                m.Quotes.Where(q => q.Round == plan.Round && plan.State != "Draft").Select(q => (long?)q.Id).FirstOrDefault(),
                plan.State != "Draft" && m.Quotes.Any(q => q.Round == plan.Round && q.Acceptance != null)))
            .ToArrayAsync(ct);

    public Task LoadPlanRequestsAsync(SalesPlan plan, CancellationToken ct) =>
        db.Entry(plan).Collection(p => p.Requests).LoadAsync(ct);

    public Task<bool> HasActiveRequestOnAnotherPlanAsync(long planId, long[] requestIds, CancellationToken ct) =>
        db.Set<PlanRequest>().AnyAsync(m => m.IsActive && m.PlanId != planId && requestIds.Contains(m.RequestId), ct);

    public Task<List<PlanRequest>> ActivePlanRequestsAsync(long planId, CancellationToken ct) =>
        db.Set<PlanRequest>().Where(m => m.PlanId == planId && m.IsActive).OrderBy(m => m.RequestId).ToListAsync(ct);

    public Task<long?> FindQuotePlanAsync(long quoteId, CancellationToken ct) =>
        db.Set<QuoteVersion>().Where(q => q.Id == quoteId).Select(q => (long?)q.PlanRequest.PlanId).SingleOrDefaultAsync(ct);

    public Task<QuoteVersion?> FindQuoteAsync(long quoteId, CancellationToken ct) =>
        db.Set<QuoteVersion>().Include(q => q.PlanRequest).ThenInclude(m => m.Plan)
            .Include(q => q.Acceptance).SingleOrDefaultAsync(q => q.Id == quoteId, ct);

    public Task LoadQuoteLinesAsync(QuoteVersion quote, CancellationToken ct) =>
        db.Entry(quote).Collection(q => q.Lines).Query().Include(l => l.StorageDays).LoadAsync(ct);

    public Task<QuoteVersion[]> QuoteHistoryAsync(long requestId, CurrentActor actor, long after, int count, CancellationToken ct) =>
        db.Set<QuoteVersion>().AsNoTracking().AsSplitQuery()
            .Include(q => q.PlanRequest).Include(q => q.Acceptance).Include(q => q.Lines).ThenInclude(l => l.StorageDays)
            .Where(q => q.Id > after && q.PlanRequest.RequestId == requestId && q.PlanRequest.Plan.CooperativeId == actor.CooperativeId &&
                (actor.Role == ParticipantRoles.Buyer ? q.BuyerId == actor.UserId : q.PlanRequest.Plan.CoordinatorId == actor.UserId))
            .OrderBy(q => q.Id).Take(count).ToArrayAsync(ct);

    public Task<List<QuoteVersion>> CurrentQuotesAsync(long planId, int round, CancellationToken ct) =>
        db.Set<QuoteVersion>().Where(q => q.PlanRequest.PlanId == planId && q.PlanRequest.IsActive && q.Round == round)
            .Include(q => q.PlanRequest).Include(q => q.Acceptance)
            .Include(q => q.Lines).ThenInclude(l => l.StorageDays)
            .OrderBy(q => q.PlanRequest.RequestId).AsSplitQuery().ToListAsync(ct);

    public Task<List<SalesOrder>> PlanOrdersAsync(long planId, CancellationToken ct) =>
        db.Set<SalesOrder>().Where(o => o.PlanId == planId).Include(o => o.Lines).OrderBy(o => o.Id).ToListAsync(ct);

    public Task<long[]> PlanOrderLineIdsAsync(long planId, CancellationToken ct) =>
        db.Set<SalesOrder>().Where(o => o.PlanId == planId).SelectMany(o => o.Lines).Select(l => l.Id)
            .OrderBy(id => id).ToArrayAsync(ct);

    public Task<long?> FindPlanOrderByLineAsync(long planId, long lineId, CancellationToken ct) =>
        (from order in db.Set<SalesOrder>()
         from line in order.Lines
         where order.PlanId == planId && line.Id == lineId
         select (long?)order.Id).SingleOrDefaultAsync(ct);

    public Task<string?> FindCancellationReasonAsync(long planId, CancellationToken ct) =>
        db.Set<PlanEvent>().Where(e => e.PlanId == planId && e.Kind == "CancellationRequested")
            .OrderBy(e => e.Id).Select(e => e.Reason).FirstOrDefaultAsync(ct);

    public Task<List<SalesOrderSummary>> ListOrdersAsync(CurrentActor actor, long after, int count, CancellationToken ct) =>
        VisibleOrders(actor).Where(o => o.Id > after).OrderBy(o => o.Id)
            .Select(o => new SalesOrderSummary(o.Id, o.PlanId, o.RequestId, o.BuyerId, o.QuoteVersionId, o.ConfirmedAtUtc, o.Plan.State))
            .Take(count).ToListAsync(ct);

    public Task<SalesOrder?> FindVisibleOrderAsync(CurrentActor actor, long id, CancellationToken ct) =>
        VisibleOrders(actor).Where(o => o.Id == id).Include(o => o.Plan)
            .Include(o => o.QuoteVersion).Include(o => o.Lines).ThenInclude(l => l.QuoteLine)
            .ThenInclude(l => l.StorageDays).AsSplitQuery().SingleOrDefaultAsync(ct);

    public Task<bool> HasOrderAsync(long id, CancellationToken ct) =>
        db.Set<SalesOrder>().AnyAsync(o => o.Id == id, ct);

    public Task<long?> FindOrderPlanAsync(long orderId, CancellationToken ct) =>
        db.Set<SalesOrder>().Where(o => o.Id == orderId).Select(o => (long?)o.PlanId).SingleOrDefaultAsync(ct);

    public Task<OrderSettlementHeader?> ReadSettlementHeaderAsync(long orderId, long? planId, CancellationToken ct) =>
        OrderById(orderId, planId).Select(o => new OrderSettlementHeader(
            o.PlanId, o.Plan.State, o.Plan.CooperativeId, o.Plan.CoordinatorId, o.BuyerId, o.ConfirmedAtUtc)).SingleOrDefaultAsync(ct);

    public Task<List<OrderSettlementLine>> ReadSettlementLinesAsync(long orderId, long? planId, CancellationToken ct) =>
        OrderById(orderId, planId).SelectMany(o => o.Lines).OrderBy(l => l.Id)
            .Select(l => new OrderSettlementLine(l.Id, l.QuoteLine.LotId, l.QuoteLine.FarmerId, l.QuoteLine.NetG,
                l.QuoteLine.TermCode, l.QuoteLine.PricePerKgBdt, l.QuoteLine.AdvanceDueBdt,
                l.QuoteLine.FreightShareBdt, l.QuoteLine.StorageFeeBdt, l.QuoteLine.FarmLabel)).ToListAsync(ct);

    private IQueryable<SalesOrder> OrderById(long orderId, long? planId)
    {
        var orders = db.Set<SalesOrder>().Where(o => o.Id == orderId);
        return planId.HasValue ? orders.Where(o => o.PlanId == planId.Value) : orders;
    }

    private IQueryable<SalesOrder> VisibleOrders(CurrentActor actor)
    {
        var orders = db.Set<SalesOrder>().AsNoTracking().Where(o => o.Plan.CooperativeId == actor.CooperativeId);
        return actor.Role == ParticipantRoles.Buyer
            ? orders.Where(o => o.BuyerId == actor.UserId)
            : orders.Where(o => o.Plan.CoordinatorId == actor.UserId);
    }
}

public sealed record SalesPlanSummary(long PlanId, long TripId, int Round, string State, byte[] Version);
public sealed record PlanRequestSummary(long RequestId, long? QuoteVersionId, bool Accepted);
public sealed record SalesOrderSummary(long OrderId, long PlanId, long RequestId, int BuyerId,
    long QuoteVersionId, DateTime ConfirmedAtUtc, string State);
public sealed record OrderSettlementHeader(long PlanId, string State, int CooperativeId, int CoordinatorId,
    int BuyerId, DateTime ConfirmedAtUtc);
public sealed record OrderSettlementLine(long OrderLineId, long LotId, int FarmerId, long BookedNetG, string TermCode,
    decimal PricePerKgBdt, decimal RequiredAdvanceBdt, decimal FreightShareBdt, decimal StorageFeeBdt, string FarmLabel);
