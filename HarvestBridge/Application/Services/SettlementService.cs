using HarvestBridge.Domain.Enums;
using HarvestBridge.Infrastructure.EF;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Application.Services
{
    // Builds the settlement view for the owning buyer or the assigned coordinator.
    public class SettlementService
    {
        private readonly AppDbContext _db;
        private readonly DemoOrderReader _orders;

        public SettlementService(AppDbContext db, DemoOrderReader orders)
        {
            _db = db;
            _orders = orders;
        }

        public async Task<ServiceResult<SettlementSummary>> GetAsync(long orderId, int actorId)
        {
            var order = await _orders.GetOrderAsync(orderId);
            if (order == null)
                return ServiceResult<SettlementSummary>.Fail(404, "order_not_found", "Order not found.");

            // Only the owning buyer or the assigned coordinator can read it.
            var isBuyer = order.BuyerId == actorId;
            var isCoordinator = order.CoordinatorId == actorId;

            if (!isBuyer && !isCoordinator)
                return ServiceResult<SettlementSummary>.Fail(403, "forbidden", "You cannot view this order.");

            var lines = await _orders.GetLinesAsync(orderId);
            var payments = await _db.Payments.AsNoTracking().Where(p => p.OrderId == orderId).ToListAsync();
            var receipt = await _db.Receipts.AsNoTracking().FirstOrDefaultAsync(r => r.OrderId == orderId);
            var cancellation = await _db.Cancellations.AsNoTracking().FirstOrDefaultAsync(c => c.OrderId == orderId);

            var summary = new SettlementSummary { OrderId = orderId };

            // Advance position for each line.
            foreach (var line in lines.OrderBy(l => l.Id))
            {
                var paid = payments
                    .Where(p => p.Kind == PaymentKind.Advance && p.OrderLineId == line.Id)
                    .Sum(p => p.Amount);

                summary.Lines.Add(new SettlementLine
                {
                    OrderLineId = line.Id,
                    FarmLabel = line.FarmLabel,
                    PaymentTerm = line.PaymentTerm,
                    AdvanceRequired = line.AdvanceRequired,
                    AdvancePaid = paid,
                    AdvanceOutstanding = Math.Max(line.AdvanceRequired - paid, 0m)
                });
            }

            // Totals.
            summary.TotalPaidIn = payments
                .Where(p => p.Kind == PaymentKind.Advance || p.Kind == PaymentKind.Delivery)
                .Sum(p => p.Amount);

            summary.TotalRefunded = payments
                .Where(p => p.Kind == PaymentKind.Refund)
                .Sum(p => p.Amount);

            // Live balance exists only after a receipt or a final cancellation.
            if (receipt != null || cancellation != null)
            {
                var invoice = receipt?.InvoiceTotal ?? 0m;   // Zero for a cancelled order
                var balance = invoice - summary.TotalPaidIn + summary.TotalRefunded;

                summary.ReceiptId = receipt?.Id;
                summary.InvoiceTotal = receipt?.InvoiceTotal;
                summary.Due = Math.Max(balance, 0m);
                summary.Credit = Math.Max(-balance, 0m);
            }

            // Stage label.
            if (cancellation != null)
                summary.Stage = "Cancelled";
            else if (receipt != null)
                summary.Stage = "ReceiptIssued";
            else if (order.Status == "CancelPending")
                summary.Stage = "CancelPending";
            else
                summary.Stage = "AwaitingReceipt";

            // Buyer view hides internal payment evidence.
            summary.Payments = isCoordinator ? payments.OrderBy(p => p.Id).ToList() : null;

            return ServiceResult<SettlementSummary>.Ok(summary);
        }
    }
}