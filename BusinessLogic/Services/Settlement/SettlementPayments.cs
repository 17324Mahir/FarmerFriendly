using HarvestBridge.BLL.DTOs.Settlement;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Settlement;

internal static class SettlementPayments
{
    internal static RecordPayment Normalize(RecordPayment input)
    {
        var reference = input.Reference.Trim().Normalize().ToUpperInvariant().Normalize();
        if (input.Kind is not ("Advance" or "Delivery" or "Refund") ||
            input.Method is not ("Cash" or "Transfer") ||
            reference.Length is 0 or > 100 ||
            input.Amount <= 0 || input.Amount > ReceiptPricing.MaxBdt ||
            decimal.Round(input.Amount, 2) != input.Amount ||
            input.OccurredAtUtc == default || input.OccurredAtUtc > DateTime.UtcNow ||
            (input.Kind == "Advance") != input.OrderLineId.HasValue)
            throw new SalesError(400, "invalid_payment", "Supply valid payment evidence, including a line for an advance only.");

        return input with
        {
            Reference = reference,
            OccurredAtUtc = AtDatabasePrecision(input.OccurredAtUtc)
        };
    }

    internal static async Task<SalesResult> RecordAsync(SalesScope scope, SettlementRepository repository,
        SettlementOrder order, CurrentActor actor, RecordPayment input, CancellationToken ct)
    {
        var existing = await repository.LockAndFindPaymentAsync(order.CooperativeId, input.Reference, ct);
        if (existing is not null)
        {
            if (existing.OrderId != order.OrderId || existing.OrderLineId != input.OrderLineId ||
                existing.Kind != input.Kind || existing.Method != input.Method ||
                existing.Amount != input.Amount || existing.OccurredAtUtc != input.OccurredAtUtc)
                throw new SalesError(409, "payment_reference_conflict", "That payment reference is already in use.");

            var priorLedger = await SettlementLedger.ReadAsync(repository, order.OrderId, ct);
            return Result(200, existing, priorLedger.Balance());
        }

        var ledger = await SettlementLedger.ReadAsync(repository, order.OrderId, ct);
        if (order.PlanState == "CancelPending")
            throw new SalesError(409, "payment_unavailable", "Wait for the cancellation to finish before recording payment.");
        switch (input.Kind)
        {
            case "Advance":
                await CheckAdvance(scope, order, ledger, input, ct);
                break;
            case "Delivery":
                if (ledger.Receipt is null || order.PlanState is not ("Confirmed" or "Completed"))
                    throw new SalesError(409, "receipt_required", "Issue a receipt before recording a delivery payment.");
                break;
            case "Refund":
                if (input.Amount > ledger.Balance().RefundableCreditBdt)
                    throw new SalesError(409, "insufficient_credit", "The refund exceeds the available credit.");
                break;
        }

        var change = input.Kind == "Refund" ? -input.Amount : input.Amount;
        if (ledger.NetPaid + change > ReceiptPricing.MaxBdt)
            throw new SalesError(409, "balance_limit", "The payment exceeds the supported ledger balance.");

        var payment = new Payment
        {
            OrderId = order.OrderId,
            CooperativeId = order.CooperativeId,
            OrderLineId = input.OrderLineId,
            Kind = input.Kind,
            Method = input.Method,
            Reference = input.Reference,
            Amount = input.Amount,
            OccurredAtUtc = input.OccurredAtUtc,
            RecordedAtUtc = AtDatabasePrecision(DateTime.UtcNow),
            RecordedBy = actor.UserId
        };
        repository.AddPayment(payment);
        await repository.SaveChangesAsync(ct);
        return Result(201, payment, ledger.Balance(change));
    }

    private static async Task CheckAdvance(SalesScope scope, SettlementOrder order, OrderLedger ledger,
        RecordPayment input, CancellationToken ct)
    {
        if (order.PlanState != "Confirmed" || ledger.Receipt is not null || ledger.Cancelled)
            throw new SalesError(409, "advance_unavailable", "Only an active unreceived order can take an advance.");
        var line = order.Lines.SingleOrDefault(l => l.OrderLineId == input.OrderLineId)
            ?? throw new SalesError(400, "invalid_order_line", "The advance must name a line on this order.");
        if (input.OccurredAtUtc < AtDatabasePrecision(order.ConfirmedAtUtc))
            throw new SalesError(400, "invalid_payment_time", "The advance must occur on or after confirmation.");
        if (input.Amount > line.RequiredAdvanceBdt - ledger.AdvanceFor(line.OrderLineId))
            throw new SalesError(409, "advance_limit", "The advance exceeds the unpaid requirement on this line.");

        var progress = await scope.Port<ILogisticsOrderAllocation>().ShipmentProgressAsync(scope, order.OrderId, ct);
        if (progress.OrderId != order.OrderId)
            throw new InvalidOperationException("Logistics returned shipment progress for another order.");
        if (progress.Milestones.Any(m => m.OrderLineId == line.OrderLineId &&
            m.Kind is "Collected" or "InStorage" or "StorageReleased" or "Returned" or "Dispatched" or "Received"))
            throw new SalesError(409, "advance_closed", "This line has already left the advance stage.");
    }

    private static DateTime AtDatabasePrecision(DateTime value) =>
        new(value.Ticks / TimeSpan.TicksPerMillisecond * TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);

    private static SalesResult Result(int status, Payment payment, AccountBalance balance) =>
        new(status, new { PaymentId = payment.Id, payment.OrderId, payment.OrderLineId, payment.Amount,
            payment.Kind, payment.Method, payment.Reference, payment.OccurredAtUtc, payment.RecordedAtUtc,
            balance.BalanceDueBdt, balance.RefundableCreditBdt });
}
