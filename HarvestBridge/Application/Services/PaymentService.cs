using HarvestBridge.Domain.Enums;
using HarvestBridge.Domain.Models;
using HarvestBridge.Infrastructure.EF;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Application.Services
{
    // Business rules for recording payment evidence.
    public class PaymentService
    {
        private readonly AppDbContext _db;
        private readonly DemoOrderReader _orders;

        public PaymentService(AppDbContext db, DemoOrderReader orders)
        {
            _db = db;
            _orders = orders;
        }

        public async Task<ServiceResult<Payment>> RecordAsync(long orderId, Payment input, int actorId)
        {
            // ---- Input checks (no database needed) ----
            if (input.Amount <= 0)
                return ServiceResult<Payment>.Fail(400, "amount_invalid", "Amount must be greater than zero.");

            if (input.OccurredAtUtc.Kind != DateTimeKind.Utc)
                return ServiceResult<Payment>.Fail(400, "time_not_utc", "occurredAtUtc must be UTC and end with Z.");

            if (input.OccurredAtUtc > DateTime.UtcNow)
                return ServiceResult<Payment>.Fail(400, "time_in_future", "Payment time cannot be in the future.");

            // Keep milliseconds only, to match datetime2(3) and make replay comparison exact.
            input.OccurredAtUtc = TrimToMilliseconds(input.OccurredAtUtc);

            // ---- Start transaction and lock the order ----
            await using var tx = await _db.Database.BeginTransactionAsync();
            await _orders.LockOrderAsync(orderId);

            var order = await _orders.GetOrderAsync(orderId);
            if (order == null)
                return ServiceResult<Payment>.Fail(404, "order_not_found", "Order not found.");

            // ---- Authorization: only the assigned coordinator ----
            if (order.CoordinatorId != actorId)
                return ServiceResult<Payment>.Fail(403, "forbidden", "Only the assigned coordinator can record payments.");

            // Fill server-side fields
            input.OrderId = orderId;
            input.CooperativeId = order.CooperativeId;
            input.RecordedBy = actorId;
            input.RecordedAtUtc = TrimToMilliseconds(DateTime.UtcNow);

            // ---- Replay check by reference ----
            var existing = await _db.Payments.AsNoTracking()
                .FirstOrDefaultAsync(p => p.CooperativeId == order.CooperativeId && p.Reference == input.Reference);

            if (existing != null)
            {
                if (IsSamePayment(existing, input))
                    return ServiceResult<Payment>.Ok(existing, 200);   // Same request again: return the original

                return ServiceResult<Payment>.Fail(409, "reference_conflict",
                    "This reference is already used for a different payment.");
            }

            // ---- Order state ----
            if (order.Status == "CancelPending")
                return ServiceResult<Payment>.Fail(409, "payments_blocked",
                    "Payments are blocked until the cancellation is finished.");

            var receipt = await _db.Receipts.AsNoTracking().FirstOrDefaultAsync(r => r.OrderId == orderId);
            var cancellation = await _db.Cancellations.AsNoTracking().FirstOrDefaultAsync(c => c.OrderId == orderId);
            var payments = await _db.Payments.AsNoTracking().Where(p => p.OrderId == orderId).ToListAsync();

            // ---- Rules for each kind ----
            ServiceResult<Payment>? error = input.Kind switch
            {
                PaymentKind.Advance => await CheckAdvanceAsync(order, input, receipt, payments),
                PaymentKind.Delivery => CheckDelivery(order, input, receipt, cancellation),
                PaymentKind.Refund => CheckRefund(input, receipt, cancellation, payments),
                _ => ServiceResult<Payment>.Fail(400, "kind_invalid", "Unknown payment kind.")
            };

            if (error != null)
                return error;

            // ---- Save ----
            _db.Payments.Add(input);

            try
            {
                await _db.SaveChangesAsync();
                await tx.CommitAsync();
                return ServiceResult<Payment>.Ok(input, 201);
            }
            catch (DbUpdateException)
            {
                // Another request saved the same reference at the same moment.
                await tx.RollbackAsync();
                _db.ChangeTracker.Clear();

                var other = await _db.Payments.AsNoTracking()
                    .FirstOrDefaultAsync(p => p.CooperativeId == input.CooperativeId && p.Reference == input.Reference);

                if (other != null && IsSamePayment(other, input))
                    return ServiceResult<Payment>.Ok(other, 200);

                if (other != null)
                    return ServiceResult<Payment>.Fail(409, "reference_conflict",
                        "This reference is already used for a different payment.");

                throw;
            }
        }

        // Advance: paid before pickup, for one line, up to its required amount.
        private async Task<ServiceResult<Payment>?> CheckAdvanceAsync(
            OrderInfo order, Payment input, Receipt? receipt, List<Payment> payments)
        {
            if (input.OrderLineId == null)
                return ServiceResult<Payment>.Fail(400, "line_required", "An advance must name an orderLineId.");

            if (order.Status != "Confirmed")
                return ServiceResult<Payment>.Fail(409, "order_not_open", "Advances are allowed only on a confirmed order.");

            if (receipt != null)
                return ServiceResult<Payment>.Fail(409, "receipt_issued", "No advance can be added after the receipt.");

            if (input.OccurredAtUtc < order.ConfirmedAtUtc)
                return ServiceResult<Payment>.Fail(400, "before_confirmation", "An advance cannot be before order confirmation.");

            var lines = await _orders.GetLinesAsync(order.Id);
            var line = lines.FirstOrDefault(l => l.Id == input.OrderLineId);

            if (line == null)
                return ServiceResult<Payment>.Fail(404, "line_not_found", "This line does not belong to the order.");

            if (line.IsCollected)
                return ServiceResult<Payment>.Fail(409, "advance_closed", "This line is already collected; advances are closed.");

            var alreadyPaid = payments
                .Where(p => p.Kind == PaymentKind.Advance && p.OrderLineId == line.Id)
                .Sum(p => p.Amount);

            var remaining = line.AdvanceRequired - alreadyPaid;

            if (input.Amount > remaining)
                return ServiceResult<Payment>.Fail(409, "advance_exceeds_requirement",
                    $"Remaining advance for this line is {remaining:0.00}.");

            return null;   // OK
        }

        // Delivery: whole-order payment after the receipt sets the invoice.
        private static ServiceResult<Payment>? CheckDelivery(
            OrderInfo order, Payment input, Receipt? receipt, Cancellation? cancellation)
        {
            if (input.OrderLineId != null)
                return ServiceResult<Payment>.Fail(400, "line_not_allowed", "A delivery payment must not name a line.");

            if (order.Status == "Cancelled" || cancellation != null)
                return ServiceResult<Payment>.Fail(409, "order_cancelled", "Delivery payments are closed for a cancelled order.");

            if (receipt == null)
                return ServiceResult<Payment>.Fail(409, "receipt_required", "Record delivery payments after the receipt is issued.");

            return null;
        }

        // Refund: only up to the current credit.
        private static ServiceResult<Payment>? CheckRefund(
            Payment input, Receipt? receipt, Cancellation? cancellation, List<Payment> payments)
        {
            if (input.OrderLineId != null)
                return ServiceResult<Payment>.Fail(400, "line_not_allowed", "A refund must not name a line.");

            if (receipt == null && cancellation == null)
                return ServiceResult<Payment>.Fail(409, "nothing_to_refund", "A refund needs a receipt or a cancellation first.");

            var credit = CurrentCredit(receipt, payments);

            if (input.Amount > credit)
                return ServiceResult<Payment>.Fail(409, "refund_exceeds_credit",
                    $"Available credit is {credit:0.00}.");

            return null;
        }

        // Live balance = invoice - (advances + delivery) + refunds.
        // Invoice is 0 for a cancelled order. Negative balance = credit.
        public static decimal CurrentCredit(Receipt? receipt, List<Payment> payments)
        {
            var invoice = receipt?.InvoiceTotal ?? 0m;

            var incoming = payments
                .Where(p => p.Kind == PaymentKind.Advance || p.Kind == PaymentKind.Delivery)
                .Sum(p => p.Amount);

            var refunds = payments
                .Where(p => p.Kind == PaymentKind.Refund)
                .Sum(p => p.Amount);

            var balance = invoice - incoming + refunds;
            return balance < 0 ? -balance : 0m;
        }

        // Same business facts = same payment (used for safe replay).
        private static bool IsSamePayment(Payment a, Payment b)
        {
            return a.OrderId == b.OrderId
                && a.OrderLineId == b.OrderLineId
                && a.Kind == b.Kind
                && a.Method == b.Method
                && a.Amount == b.Amount
                && a.OccurredAtUtc == b.OccurredAtUtc;
        }

        private static DateTime TrimToMilliseconds(DateTime value)
        {
            return new DateTime(value.Ticks - value.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        }
    }
}