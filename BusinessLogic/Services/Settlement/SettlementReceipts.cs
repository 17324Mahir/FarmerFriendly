using HarvestBridge.BLL.DTOs.Settlement;
using HarvestBridge.BLL.Services.Sales;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.BLL.Services.Sales.Orders;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Services.Settlement;

internal static class SettlementReceipts
{
    internal static IssueReceipt Normalize(IssueReceipt command)
    {
        if (command.Lines.Any(line => line is null))
            throw new SalesError(400, "invalid_receipt_lines", "Every receipt entry must include its source line.");
        var lines = command.Lines.Select(line => line! with
        {
            DiscrepancyNote = string.IsNullOrWhiteSpace(line!.DiscrepancyNote) ? null : line.DiscrepancyNote.Trim()
        }).OrderBy(line => line.OrderLineId).ToArray();
        if (lines.Select(line => line.OrderLineId).Distinct().Count() != lines.Length)
            throw new SalesError(400, "invalid_receipt_lines", "Include every source line exactly once.");
        return new IssueReceipt(lines);
    }

    internal static async Task<SalesResult> IssueAsync(SalesScope scope, SettlementRepository repository,
        SettlementOrder order, CurrentActor actor, IssueReceipt command, CancellationToken ct)
    {
        var ledger = await SettlementLedger.ReadAsync(repository, order.OrderId, ct);
        if (ledger.Receipt is not null)
            throw new SalesError(409, "receipt_already_issued", "This order already has a final receipt.");
        if (order.PlanState != "Confirmed" || ledger.Cancelled)
            throw new SalesError(409, "receipt_unavailable", "Only an active confirmed order can receive a receipt.");

        var submitted = command.Lines.Select(line => line!).ToDictionary(line => line.OrderLineId);
        if (submitted.Count != order.Lines.Count || order.Lines.Any(line => !submitted.ContainsKey(line.OrderLineId)))
            throw new SalesError(400, "invalid_receipt_lines", "Include every source line of this order exactly once.");

        var shipment = scope.Port<ISettlementShipmentEvidence>();
        var dispatched = await DispatchAsync(shipment, scope, order, ct);
        if (order.Lines.Count == 0 || dispatched.Count != order.Lines.Count)
            throw new SalesError(409, "dispatch_required", "Wait until every source line is dispatched before issuing a receipt.");

        var receipt = new Receipt { OrderId = order.OrderId, IssuedBy = actor.UserId, IssuedAtUtc = DateTime.UtcNow };
        foreach (var line in order.Lines)
        {
            var input = submitted[line.OrderLineId];
            var quantity = dispatched[line.OrderLineId];
            ReceiptPricing.ValidateQuantities(quantity, input.DeliveredG, input.AcceptedG, input.DiscrepancyNote);
            receipt.Lines.Add(new ReceiptLine
            {
                OrderId = order.OrderId,
                OrderLineId = line.OrderLineId,
                FarmLabel = line.FarmLabel,
                DispatchedG = quantity,
                DeliveredG = input.DeliveredG,
                AcceptedG = input.AcceptedG,
                DiscrepancyNote = input.DiscrepancyNote,
                PricePerKg = line.PricePerKgBdt,
                AcceptedValue = ReceiptPricing.AcceptedProduce(input.AcceptedG, line.PricePerKgBdt),
                FreightShare = line.FreightShareBdt,
                StorageShare = line.StorageFeeBdt,
                AdvancePaidAtIssue = ledger.AdvanceFor(line.OrderLineId)
            });
        }
        ReceiptPricing.ApplyTotals(receipt, ledger.NetPaid);

        repository.AddReceipt(receipt);
        await repository.SaveChangesAsync(ct);
        await shipment.AppendReceivedAsync(scope, order.OrderId, order.Lines.Select(line => line.OrderLineId).ToArray(), ct);
        await repository.SaveChangesAsync(ct);
        await OrderLifecycle.UpdateFromEvidenceAsync(scope, order.PlanId, actor, ct);
        return new SalesResult(201, new { ReceiptId = receipt.Id, receipt.OrderId, receipt.InvoiceTotal,
            receipt.DueAtIssue, receipt.CreditAtIssue });
    }

    internal static async Task<Dictionary<long, long>> DispatchAsync(ISettlementShipmentEvidence shipment,
        SalesScope scope, SettlementOrder order, CancellationToken ct)
    {
        var book = order.Lines.ToDictionary(line => line.OrderLineId, line => line.BookedNetG);
        var result = new Dictionary<long, long>();
        foreach (var line in await shipment.GetDispatchFactsAsync(scope, order.OrderId, ct))
        {
            if (!book.TryGetValue(line.OrderLineId, out var booked) || line.DispatchedG <= 0 ||
                line.DispatchedG > booked || !result.TryAdd(line.OrderLineId, line.DispatchedG))
                throw new InvalidOperationException("Logistics returned invalid dispatch quantities for this order.");
        }
        return result;
    }

    internal static async Task<Receipt> ReadAsync(SettlementRepository repository, long orderId, long receiptId,
        CancellationToken ct) =>
        await repository.FindReceiptAsync(orderId, receiptId, ct)
        ?? throw new SalesError(404, "not_found", "Receipt not found on this order.");

    internal static object View(Receipt receipt) => new
    {
        ReceiptId = receipt.Id, receipt.OrderId, receipt.IssuedAtUtc,
        receipt.ProduceTotal, receipt.FreightTotal, receipt.StorageTotal, receipt.InvoiceTotal,
        receipt.NetPaidAtIssue, receipt.DueAtIssue, receipt.CreditAtIssue,
        Lines = receipt.Lines.OrderBy(l => l.OrderLineId).Select(l => new {
            l.OrderLineId, l.FarmLabel, l.DispatchedG, l.DeliveredG, l.AcceptedG,
            RejectedG = l.DeliveredG - l.AcceptedG, ShortG = l.DispatchedG - l.DeliveredG,
            l.DiscrepancyNote, l.PricePerKg, l.AcceptedValue, l.FreightShare, l.StorageShare, l.AdvancePaidAtIssue
        }).ToArray()
    };
}
