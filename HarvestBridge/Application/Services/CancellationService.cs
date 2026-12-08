using HarvestBridge.Domain.Enums;
using HarvestBridge.Domain.Models;
using HarvestBridge.Infrastructure.EF;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Application.Services
{
    // Contract exposed to Sales: financial closeout of a pre-dispatch cancellation.
    public class CancellationService
    {
        private readonly AppDbContext _db;
        private readonly DemoOrderReader _orders;

        public CancellationService(AppDbContext db, DemoOrderReader orders)
        {
            _db = db;
            _orders = orders;
        }

        public async Task<ServiceResult<Cancellation>> RecordAsync(long orderId, string reason, int actorId)
        {
            await using var tx = await _db.Database.BeginTransactionAsync();
            await _orders.LockOrderAsync(orderId);

            var order = await _orders.GetOrderAsync(orderId);
            if (order == null)
                return ServiceResult<Cancellation>.Fail(404, "order_not_found", "Order not found.");

            if (order.CoordinatorId != actorId)
                return ServiceResult<Cancellation>.Fail(403, "forbidden", "Only the assigned coordinator can cancel.");

            // Replay: return the existing closeout.
            var existing = await _db.Cancellations.AsNoTracking().FirstOrDefaultAsync(c => c.OrderId == orderId);
            if (existing != null)
                return ServiceResult<Cancellation>.Ok(existing, 200);

            // A receipt and a cancellation cannot both exist.
            if (await _db.Receipts.AnyAsync(r => r.OrderId == orderId))
                return ServiceResult<Cancellation>.Fail(409, "receipt_issued", "The order already has a receipt.");

            // Only before dispatch; after dispatch it goes to the dispute workflow.
            var lines = await _orders.GetLinesAsync(orderId);
            if (lines.Any(l => l.DispatchedG != null))
                return ServiceResult<Cancellation>.Fail(409, "already_dispatched", "A dispatched order cannot be cancelled here.");

            if (order.Status != "Confirmed" && order.Status != "CancelPending")
                return ServiceResult<Cancellation>.Fail(409, "order_not_cancellable", "This order cannot be cancelled.");

            // Refundable = net money paid so far (undelivered charges are waived).
            var payments = await _db.Payments.AsNoTracking().Where(p => p.OrderId == orderId).ToListAsync();
            var incoming = payments.Where(p => p.Kind != PaymentKind.Refund).Sum(p => p.Amount);
            var refunds = payments.Where(p => p.Kind == PaymentKind.Refund).Sum(p => p.Amount);

            var cancellation = new Cancellation
            {
                OrderId = orderId,
                RecordedAtUtc = TrimToMilliseconds(DateTime.UtcNow),
                RecordedBy = actorId,
                RefundableAtCancellation = Math.Max(incoming - refunds, 0m),
                Reason = reason.Trim()
            };

            _db.Cancellations.Add(cancellation);
            await _db.SaveChangesAsync();

            // Demo stand-in: Sales marks the order cancelled in the same transaction.
            await _orders.SetOrderStatusAsync(orderId, "Cancelled");

            await tx.CommitAsync();
            return ServiceResult<Cancellation>.Ok(cancellation, 201);
        }

        private static DateTime TrimToMilliseconds(DateTime value)
        {
            return new DateTime(value.Ticks - value.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        }
    }
}