using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Settlement;

internal sealed record AccountBalance(decimal? BalanceDueBdt, decimal RefundableCreditBdt);

internal sealed record OrderLedger(IReadOnlyList<Payment> Payments, Receipt? Receipt, bool Cancelled)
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
    internal static async Task<OrderLedger> ReadAsync(SettlementRepository repository, long orderId, CancellationToken ct)
    {
        var (payments, receipt, cancelled) = await repository.ReadLedgerAsync(orderId, ct);
        return new OrderLedger(payments, receipt, cancelled);
    }

    public async Task<SettlementProgress> SettlementProgressAsync(SalesScope scope, long orderId, CancellationToken ct)
    {
        var repository = scope.Port<SettlementRepository>();
        var ledger = await ReadAsync(repository, orderId, ct);
        var openIssue = ledger.Receipt is { } receipt && await repository.HasOpenDisputeAsync(receipt.Id, ct);
        var balance = ledger.Balance();
        return new SettlementProgress(orderId, ledger.Receipt is not null, openIssue,
            ledger.AdvancesPaid, balance.BalanceDueBdt, balance.RefundableCreditBdt);
    }

    public async Task RecordCancellationAsync(SalesScope scope, long orderId, CurrentActor actor,
        string reason, CancellationToken ct)
    {
        var repository = scope.Port<SettlementRepository>();
        if (!repository.HasActiveTransaction)
            throw new InvalidOperationException("Cancellation requires the Sales transaction.");
        var order = await repository.FindCancellationOrderAsync(orderId, ct)
            ?? throw new SalesError(404, "not_found", "Order not found.");
        if (actor.CooperativeId != order.CooperativeId)
            throw new SalesError(403, "forbidden", "Access denied.");
        var ledger = await ReadAsync(repository, orderId, ct);
        if (ledger.Cancelled) return;
        if (ledger.Receipt is not null || order.State is not ("Confirmed" or "CancelPending"))
            throw new SalesError(409, "cancellation_unavailable", "The order cannot be financially cancelled.");

        repository.AddCancellation(new Cancellation
        {
            OrderId = orderId,
            Reason = reason,
            RecordedBy = actor.UserId,
            RecordedAtUtc = DateTime.UtcNow,
            RefundableAtCancellation = Math.Max(ledger.NetPaid, 0)
        });
        await repository.SaveChangesAsync(ct);
    }
}

internal sealed class AdvanceGate : IAdvanceGate
{
    public async Task EnsureCollectableAsync(SalesScope scope, long orderLineId, CancellationToken ct)
    {
        var repository = scope.Port<SettlementRepository>();
        var line = await repository.FindAdvanceLineAsync(orderLineId, ct)
            ?? throw new SalesError(404, "not_found", "Order line not found.");
        var plan = await scope.LockPlan(line.PlanId, ct);
        if (plan.State != "Confirmed")
            throw new SalesError(409, "collection_unavailable", "Only an active confirmed order may be collected.");
        var advances = await repository.AdvanceAmountsAsync(line.OrderId, orderLineId, ct);
        if (advances.Sum() < line.AdvanceDueBdt)
            throw new SalesError(409, "advance_required", "Record the required advance before collecting this line.");
    }
}
