using HarvestBridge.Domain.Enums;
using HarvestBridge.Domain.Models;
using HarvestBridge.Infrastructure.EF;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Application.Services
{
    // Buyer receiving, invoice calculation and receipt reads.
    public class ReceiptService
    {
        private readonly AppDbContext _db;
        private readonly DemoOrderReader _orders;

        public ReceiptService(AppDbContext db, DemoOrderReader orders)
        {
            _db = db;
            _orders = orders;
        }

        // POST: issue the receipt for an order.
        public async Task<ServiceResult<Receipt>> CreateAsync(long orderId, List<ReceivingLineInput> input, int actorId)
        {
            await using var tx = await _db.Database.BeginTransactionAsync();
            await _orders.LockOrderAsync(orderId);   // Payments and receiving run one at a time

            var order = await _orders.GetOrderAsync(orderId);
            if (order == null)
                return ServiceResult<Receipt>.Fail(404, "order_not_found", "Order not found.");

            // Only the buyer who owns the order can submit receiving.
            if (order.BuyerId != actorId)
                return ServiceResult<Receipt>.Fail(403, "forbidden", "Only the owning buyer can submit receiving.");

            // Replay: same submission returns the saved receipt; different values are rejected.
            var existing = await _db.Receipts.AsNoTracking()
                .Include(r => r.Lines)
                .FirstOrDefaultAsync(r => r.OrderId == orderId);

            if (existing != null)
            {
                return IsSameReceiving(existing, input)
                    ? ServiceResult<Receipt>.Ok(existing, 200)
                    : ServiceResult<Receipt>.Fail(409, "receipt_exists",
                        "Receiving for this order is already closed with different values.");
            }

            // Order must be confirmed and not cancelled.
            var cancelled = await _db.Cancellations.AnyAsync(c => c.OrderId == orderId);
            if (cancelled || order.Status != "Confirmed")
                return ServiceResult<Receipt>.Fail(409, "order_not_receivable", "This order cannot be received.");

            var lines = await _orders.GetLinesAsync(orderId);

            // Every line must be dispatched first.
            var notDispatched = lines.Where(l => l.DispatchedG == null).Select(l => l.Id).ToList();
            if (notDispatched.Count > 0)
                return ServiceResult<Receipt>.Fail(409, "not_dispatched",
                    $"Line(s) {string.Join(", ", notDispatched)} are not dispatched yet.");

            // The buyer must send every line exactly once.
            var sameSet = input.Count == lines.Count
                && input.Select(i => i.OrderLineId).Distinct().Count() == input.Count
                && lines.All(l => input.Any(i => i.OrderLineId == l.Id));

            if (!sameSet)
                return ServiceResult<Receipt>.Fail(400, "lines_mismatch", "Send every line of this order exactly once.");

            var payments = await _db.Payments.AsNoTracking().Where(p => p.OrderId == orderId).ToListAsync();

            var receipt = new Receipt
            {
                OrderId = orderId,
                IssuedBy = actorId,
                IssuedAtUtc = TrimToMilliseconds(DateTime.UtcNow)
            };

            // ---- Build each line ----
            foreach (var line in lines.OrderBy(l => l.Id))
            {
                var item = input.First(i => i.OrderLineId == line.Id);
                var dispatched = line.DispatchedG!.Value;

                // 0 <= accepted <= delivered <= dispatched
                if (item.AcceptedG < 0 || item.AcceptedG > item.DeliveredG || item.DeliveredG > dispatched)
                    return ServiceResult<Receipt>.Fail(400, "quantities_invalid",
                        $"Line {line.Id}: need 0 <= accepted <= delivered <= dispatched ({dispatched} g).");

                // A note is required when anything is short or rejected.
                var hasGap = item.DeliveredG != dispatched || item.AcceptedG != item.DeliveredG;
                if (hasGap && string.IsNullOrWhiteSpace(item.DiscrepancyNote))
                    return ServiceResult<Receipt>.Fail(400, "note_required",
                        $"Line {line.Id}: explain the short or rejected quantity.");

                // Accepted grams x price per kg / 1000, rounded to 0.01 (midpoint away from zero).
                var acceptedValue = Math.Round(item.AcceptedG * line.PricePerKg / 1000m, 2,
                    MidpointRounding.AwayFromZero);

                var advancePaid = payments
                    .Where(p => p.Kind == PaymentKind.Advance && p.OrderLineId == line.Id)
                    .Sum(p => p.Amount);

                receipt.Lines.Add(new ReceiptLine
                {
                    OrderLineId = line.Id,
                    OrderId = orderId,
                    FarmLabel = line.FarmLabel,              // Copied so a rename cannot change it
                    DispatchedG = dispatched,
                    DeliveredG = item.DeliveredG,
                    AcceptedG = item.AcceptedG,
                    DiscrepancyNote = item.DiscrepancyNote,
                    PricePerKg = line.PricePerKg,
                    AcceptedValue = acceptedValue,
                    FreightShare = line.FreightShare,        // Fixed quoted freight
                    StorageShare = line.StorageShare,        // Fixed quoted storage
                    AdvancePaidAtIssue = advancePaid
                });
            }

            // ---- Header totals ----
            receipt.ProduceTotal = receipt.Lines.Sum(l => l.AcceptedValue);
            receipt.FreightTotal = receipt.Lines.Sum(l => l.FreightShare);
            receipt.StorageTotal = receipt.Lines.Sum(l => l.StorageShare);
            receipt.InvoiceTotal = receipt.ProduceTotal + receipt.FreightTotal + receipt.StorageTotal;

            var incoming = payments
                .Where(p => p.Kind == PaymentKind.Advance || p.Kind == PaymentKind.Delivery)
                .Sum(p => p.Amount);
            var refunds = payments
                .Where(p => p.Kind == PaymentKind.Refund)
                .Sum(p => p.Amount);
            var netPaid = incoming - refunds;

            receipt.NetPaidAtIssue = netPaid;
            receipt.DueAtIssue = Math.Max(receipt.InvoiceTotal - netPaid, 0m);
            receipt.CreditAtIssue = Math.Max(netPaid - receipt.InvoiceTotal, 0m);

            // ---- Save ----
            _db.Receipts.Add(receipt);

            try
            {
                await _db.SaveChangesAsync();
                await tx.CommitAsync();
                return ServiceResult<Receipt>.Ok(receipt, 201);
            }
            catch (DbUpdateException)
            {
                // Another request issued the receipt at the same moment.
                await tx.RollbackAsync();
                _db.ChangeTracker.Clear();

                var other = await _db.Receipts.AsNoTracking()
                    .Include(r => r.Lines)
                    .FirstOrDefaultAsync(r => r.OrderId == orderId);

                if (other != null)
                {
                    return IsSameReceiving(other, input)
                        ? ServiceResult<Receipt>.Ok(other, 200)
                        : ServiceResult<Receipt>.Fail(409, "receipt_exists",
                            "Receiving for this order is already closed with different values.");
                }

                throw;
            }
        }

        // GET: read one saved receipt.
        public async Task<ServiceResult<Receipt>> GetAsync(long orderId, long receiptId, int actorId)
        {
            var order = await _orders.GetOrderAsync(orderId);
            if (order == null)
                return ServiceResult<Receipt>.Fail(404, "order_not_found", "Order not found.");

            if (order.BuyerId != actorId && order.CoordinatorId != actorId)
                return ServiceResult<Receipt>.Fail(403, "forbidden", "You cannot view this order.");

            var receipt = await _db.Receipts.AsNoTracking()
                .Include(r => r.Lines.OrderBy(l => l.OrderLineId))
                .FirstOrDefaultAsync(r => r.Id == receiptId && r.OrderId == orderId);

            if (receipt == null)
                return ServiceResult<Receipt>.Fail(404, "receipt_not_found", "Receipt not found for this order.");

            return ServiceResult<Receipt>.Ok(receipt);
        }

        // Same lines with the same quantities and notes = same submission.
        private static bool IsSameReceiving(Receipt existing, List<ReceivingLineInput> input)
        {
            return existing.Lines.Count == input.Count
                && input.All(i => existing.Lines.Any(l =>
                    l.OrderLineId == i.OrderLineId
                    && l.DeliveredG == i.DeliveredG
                    && l.AcceptedG == i.AcceptedG
                    && (l.DiscrepancyNote ?? "") == (i.DiscrepancyNote ?? "")));
        }

        private static DateTime TrimToMilliseconds(DateTime value)
        {
            return new DateTime(value.Ticks - value.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        }
    }
}