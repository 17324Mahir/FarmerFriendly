using HarvestBridge.Api.Modules.Sales;
using HarvestBridge.Api.Modules.Sales.Contracts;
using HarvestBridge.Api.Platform.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Modules.Settlement;

internal sealed record AccountBalance(decimal? BalanceDueBdt, decimal RefundableCreditBdt);

internal sealed record OrderLedger(List<Payment> Payments, Receipt? Receipt, bool Cancelled)
{
    internal decimal AdvancesPaid => Payments.Where(p => p.Kind == "Advance").Sum(p => p.Amount);
    internal decimal AdvanceFor(long lineId) =>
        Payments.Where(p => p.Kind == "Advance" && p.OrderLineId == lineId).Sum(p => p.Amount);
    internal decimal NetPaid => Payments.Sum(p => p.Kind == "Refund" ? -p.Amount : p.Amount);

    internal AccountBalance Balance(decimal change = 0)
    {
        if (Receipt is null && !Cancelled)
            return new AccountBalance(null, 0);
        var remaining = (Receipt?.InvoiceTotal ?? 0) - NetPaid - change;
        return new AccountBalance(Math.Max(remaining, 0), Math.Max(-remaining, 0));
    }
}

internal sealed class SettlementLedger : ISettlementOrders
{
    internal static async Task<OrderLedger> ReadAsync(SalesScope scope, long orderId, CancellationToken ct)
    {
        var payments = await scope.Db.Set<Payment>().AsNoTracking().Where(p => p.OrderId == orderId)
            .OrderBy(p => p.Id).ToListAsync(ct);
        var receipt = await scope.Db.Set<Receipt>().AsNoTracking().SingleOrDefaultAsync(r => r.OrderId == orderId, ct);
        var cancelled = await scope.Db.Set<Cancellation>().AnyAsync(c => c.OrderId == orderId, ct);
        return new OrderLedger(payments, receipt, cancelled);
    }

    public async Task<SettlementProgress> SettlementProgressAsync(SalesScope scope, long orderId, CancellationToken ct)
    {
        var ledger = await ReadAsync(scope, orderId, ct);
        var openIssue = ledger.Receipt is { } receipt && await scope.Db.Set<Dispute>()
            .AnyAsync(d => d.ReceiptId == receipt.Id && d.Status == "Open", ct);
        var balance = ledger.Balance();
        return new SettlementProgress(orderId, ledger.Receipt is not null, openIssue,
            ledger.AdvancesPaid, balance.BalanceDueBdt, balance.RefundableCreditBdt);
    }

    public async Task RecordCancellationAsync(SalesScope scope, long orderId, CurrentActor actor,
        string reason, CancellationToken ct)
    {
        if (scope.Db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Cancellation requires the Sales transaction.");
        var order = await scope.Db.Set<SalesOrder>().Where(o => o.Id == orderId)
            .Select(o => new { o.Plan.CooperativeId, o.Plan.State }).SingleOrDefaultAsync(ct)
            ?? throw new SalesError(404, "not_found", "Order not found.");
        if (actor.CooperativeId != order.CooperativeId)
            throw new SalesError(403, "forbidden", "Access denied.");
        var ledger = await ReadAsync(scope, orderId, ct);
        if (ledger.Cancelled) return;
        if (ledger.Receipt is not null || order.State is not ("Confirmed" or "CancelPending"))
            throw new SalesError(409, "cancellation_unavailable", "The order cannot be financially cancelled.");

        scope.Db.Add(new Cancellation
        {
            OrderId = orderId,
            Reason = reason,
            RecordedBy = actor.UserId,
            RecordedAtUtc = DateTime.UtcNow,
            RefundableAtCancellation = Math.Max(ledger.NetPaid, 0)
        });
        await scope.Db.SaveChangesAsync(ct);
    }
}

internal sealed class AdvanceGate : IAdvanceGate
{
    public async Task EnsureCollectableAsync(SalesScope scope, long orderLineId, CancellationToken ct)
    {
        var line = await (from entry in scope.Db.Set<OrderLine>()
            join order in scope.Db.Set<SalesOrder>() on entry.OrderId equals order.Id
            where entry.Id == orderLineId
            select new { order.PlanId, entry.OrderId, entry.QuoteLine.AdvanceDueBdt }).SingleOrDefaultAsync(ct)
            ?? throw new SalesError(404, "not_found", "Order line not found.");
        var plan = await scope.LockPlan(line.PlanId, ct);
        if (plan.State != "Confirmed")
            throw new SalesError(409, "collection_unavailable", "Only an active confirmed order may be collected.");
        var advances = await scope.Db.Set<Payment>().Where(p =>
            p.OrderId == line.OrderId && p.OrderLineId == orderLineId && p.Kind == "Advance")
            .Select(p => p.Amount).ToArrayAsync(ct);
        if (advances.Sum() < line.AdvanceDueBdt)
            throw new SalesError(409, "advance_required", "Record the required advance before collecting this line.");
    }
}
