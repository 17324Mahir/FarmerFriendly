using System.Security.Cryptography;
using System.Text;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace HarvestBridge.DAL.Repositories;

public sealed class SettlementRepository(HarvestBridgeDbContext db)
{
    public bool HasActiveTransaction => db.Database.CurrentTransaction is not null;

    public async Task<(List<Payment> Payments, Receipt? Receipt, bool Cancelled)> ReadLedgerAsync(
        long orderId, CancellationToken ct)
    {
        var payments = await db.Set<Payment>().AsNoTracking().Where(p => p.OrderId == orderId)
            .OrderBy(p => p.Id).ToListAsync(ct);
        var receipt = await db.Set<Receipt>().AsNoTracking().SingleOrDefaultAsync(r => r.OrderId == orderId, ct);
        var cancelled = await db.Set<Cancellation>().AnyAsync(c => c.OrderId == orderId, ct);
        return (payments, receipt, cancelled);
    }

    public Task<Receipt?> FindReceiptAsync(long orderId, long receiptId, CancellationToken ct) =>
        db.Set<Receipt>().AsNoTracking().Include(r => r.Lines)
            .SingleOrDefaultAsync(r => r.Id == receiptId && r.OrderId == orderId, ct);

    public Task<bool> HasReceiptLineAsync(long orderId, long receiptId, long orderLineId, CancellationToken ct) =>
        db.Set<ReceiptLine>().AnyAsync(line => line.ReceiptId == receiptId && line.OrderLineId == orderLineId &&
            line.OrderId == orderId, ct);

    public Task<List<Dispute>> ListDisputesAsync(long orderId, long afterId, int count, CancellationToken ct) =>
        ForOrder(orderId).AsNoTracking().Where(d => d.Id > afterId).OrderBy(d => d.Id)
            .Take(count).ToListAsync(ct);

    public Task<Dispute?> FindDisputeAsync(long orderId, long disputeId, CancellationToken ct) =>
        ForOrder(orderId).SingleOrDefaultAsync(d => d.Id == disputeId, ct);

    public Task<bool> HasOpenDisputeAsync(long receiptId, CancellationToken ct) =>
        db.Set<Dispute>().AnyAsync(d => d.ReceiptId == receiptId && d.Status == "Open", ct);

    public Task<bool> HasOpenLineDisputeAsync(long orderId, long receiptId, long orderLineId, CancellationToken ct) =>
        ForOrder(orderId).AnyAsync(d => d.ReceiptId == receiptId && d.OrderLineId == orderLineId && d.Status == "Open", ct);

    public Task<OrderCancellationFacts?> FindCancellationOrderAsync(long orderId, CancellationToken ct) =>
        db.Set<SalesOrder>().Where(o => o.Id == orderId)
            .Select(o => new OrderCancellationFacts(o.Plan.CooperativeId, o.Plan.State)).SingleOrDefaultAsync(ct);

    public Task<AdvanceLineFacts?> FindAdvanceLineAsync(long orderLineId, CancellationToken ct) =>
        (from entry in db.Set<OrderLine>()
         join order in db.Set<SalesOrder>() on entry.OrderId equals order.Id
         where entry.Id == orderLineId
         select new AdvanceLineFacts(order.PlanId, entry.OrderId, entry.QuoteLine.AdvanceDueBdt)).SingleOrDefaultAsync(ct);

    public Task<decimal[]> AdvanceAmountsAsync(long orderId, long orderLineId, CancellationToken ct) =>
        db.Set<Payment>().Where(p => p.OrderId == orderId && p.OrderLineId == orderLineId && p.Kind == "Advance")
            .Select(p => p.Amount).ToArrayAsync(ct);

    public async Task<Payment?> LockAndFindPaymentAsync(int cooperativeId, string reference, CancellationToken ct)
    {
        var payments = db.Set<Payment>();
        if (!db.Database.IsSqlServer())
            return await payments.SingleOrDefaultAsync(p => p.CooperativeId == cooperativeId && p.Reference == reference, ct);

        // Close the cross-order race without holding serializable gap locks for unrelated references.
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reference)));
        var resource = $"HarvestBridge:payment:{cooperativeId}:{digest}";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"DECLARE @result int; EXEC @result=sys.sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=5000; IF @result < 0 THROW 51001, 'Payment lock unavailable.', 1;", ct);
        var entity = db.Model.FindEntityType(typeof(Payment))!;
        var table = db.GetService<ISqlGenerationHelper>().DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
        var sql = $"SELECT * FROM {table} WITH (READCOMMITTEDLOCK) WHERE [CooperativeId] = {{0}} AND [Reference] = {{1}}";
        return await payments.FromSqlRaw(sql, cooperativeId, reference).SingleOrDefaultAsync(ct);
    }

    public void AddPayment(Payment payment) => db.Add(payment);
    public void AddReceipt(Receipt receipt) => db.Add(receipt);
    public void AddDispute(Dispute dispute) => db.Add(dispute);
    public void AddCancellation(Cancellation cancellation) => db.Add(cancellation);
    public Task SaveChangesAsync(CancellationToken ct) => db.SaveChangesAsync(ct);

    private IQueryable<Dispute> ForOrder(long orderId) =>
        db.Set<Dispute>().Where(d => d.ReceiptLine!.OrderId == orderId);
}

public sealed record OrderCancellationFacts(int CooperativeId, string State);
public sealed record AdvanceLineFacts(long PlanId, long OrderId, decimal AdvanceDueBdt);
