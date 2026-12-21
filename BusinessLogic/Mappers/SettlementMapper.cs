using HarvestBridge.BLL.DTOs.Settlement;
using HarvestBridge.BLL.Services.Sales.Contracts;
using HarvestBridge.DAL.Model;

namespace HarvestBridge.BLL.Mappers;

public static class SettlementMapper
{
    public static SettlementSummaryResponse ToSummary(
        long orderId,
        long? receiptId,
        bool receiptIssued,
        decimal advancesPaid,
        decimal? balanceDue,
        decimal refundableCredit,
        IReadOnlyList<SettlementLine> lines,
        IReadOnlyDictionary<long, long> dispatched,
        IReadOnlyList<Payment> payments,
        bool includePayments) =>
        new(orderId, receiptId, receiptIssued, advancesPaid, balanceDue, refundableCredit,
            lines.Select(line => new SettlementLineResponse(
                line.OrderLineId,
                dispatched.TryGetValue(line.OrderLineId, out var grams) ? grams : null,
                line.RequiredAdvanceBdt,
                payments.Where(payment => payment.Kind == "Advance" &&
                    payment.OrderLineId == line.OrderLineId).Sum(payment => payment.Amount))).ToArray(),
            includePayments ? payments.Select(ToPaymentSummary).ToArray() : null);

    public static PaymentRecordedResponse ToPaymentRecorded(
        Payment payment, decimal? balanceDue, decimal refundableCredit) =>
        new(payment.Id, payment.OrderId, payment.OrderLineId, payment.Amount, payment.Kind,
            payment.Method, payment.Reference, payment.OccurredAtUtc, payment.RecordedAtUtc,
            balanceDue, refundableCredit);

    public static ReceiptCreatedResponse ToReceiptCreated(Receipt receipt) =>
        new(receipt.Id, receipt.OrderId, receipt.InvoiceTotal, receipt.DueAtIssue, receipt.CreditAtIssue);

    public static ReceiptResponse ToReceipt(Receipt receipt) =>
        new(receipt.Id, receipt.OrderId, receipt.IssuedAtUtc, receipt.ProduceTotal,
            receipt.FreightTotal, receipt.StorageTotal, receipt.InvoiceTotal, receipt.NetPaidAtIssue,
            receipt.DueAtIssue, receipt.CreditAtIssue,
            receipt.Lines.OrderBy(line => line.OrderLineId).Select(ToReceiptLine).ToArray());

    public static DisputeResponse ToDispute(Dispute dispute, string etag) =>
        new(dispute.Id, dispute.ReceiptId, dispute.OrderLineId, dispute.OpenedAtUtc,
            dispute.Reason, dispute.Status, dispute.Resolution, dispute.ResolvedAtUtc, etag);

    public static DisputesPageResponse ToDisputesPage(
        IEnumerable<DisputeResponse> disputes, string? nextCursor) =>
        new(disputes.ToArray(), nextCursor);

    private static SettlementPaymentResponse ToPaymentSummary(Payment payment) =>
        new(payment.Id, payment.OrderLineId, payment.Kind, payment.Method, payment.Amount,
            payment.Reference, payment.RecordedBy, payment.OccurredAtUtc, payment.RecordedAtUtc);

    private static ReceiptLineResponse ToReceiptLine(ReceiptLine line) =>
        new(line.OrderLineId, line.FarmLabel, line.DispatchedG, line.DeliveredG, line.AcceptedG,
            line.DeliveredG - line.AcceptedG, line.DispatchedG - line.DeliveredG,
            line.DiscrepancyNote, line.PricePerKg, line.AcceptedValue, line.FreightShare,
            line.StorageShare, line.AdvancePaidAtIssue);
}
