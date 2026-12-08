using HarvestBridge.Domain.Enums;
using HarvestBridge.Domain.Models;
using HarvestBridge.Infrastructure.EF;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Application.Services
{
    // Opening, listing and resolving disputes on receipt lines.
    public class DisputeService
    {
        private readonly AppDbContext _db;
        private readonly DemoOrderReader _orders;

        public DisputeService(AppDbContext db, DemoOrderReader orders)
        {
            _db = db;
            _orders = orders;
        }

        // Buyer opens a dispute on one received line.
        public async Task<ServiceResult<Dispute>> OpenAsync(
            long orderId, long receiptId, long orderLineId, string reason, int actorId)
        {
            var order = await _orders.GetOrderAsync(orderId);
            if (order == null)
                return ServiceResult<Dispute>.Fail(404, "order_not_found", "Order not found.");

            if (order.BuyerId != actorId)
                return ServiceResult<Dispute>.Fail(403, "forbidden", "Only the owning buyer can open a dispute.");

            // The line must be on this order's receipt.
            var lineExists = await _db.ReceiptLines.AnyAsync(l =>
                l.ReceiptId == receiptId && l.OrderLineId == orderLineId && l.OrderId == orderId);

            if (!lineExists)
                return ServiceResult<Dispute>.Fail(404, "receipt_line_not_found",
                    "This receipt line does not belong to the order.");

            // Only one open dispute per line.
            var alreadyOpen = await _db.Disputes.AnyAsync(d =>
                d.ReceiptId == receiptId && d.OrderLineId == orderLineId && d.Status == DisputeStatus.Open);

            if (alreadyOpen)
                return ServiceResult<Dispute>.Fail(409, "dispute_open", "This line already has an open dispute.");

            var dispute = new Dispute
            {
                ReceiptId = receiptId,
                OrderLineId = orderLineId,
                OpenedBy = actorId,
                OpenedAtUtc = TrimToMilliseconds(DateTime.UtcNow),
                Reason = reason.Trim(),
                Status = DisputeStatus.Open
            };

            _db.Disputes.Add(dispute);

            try
            {
                await _db.SaveChangesAsync();   // Version (rowversion) is filled by SQL Server
                return ServiceResult<Dispute>.Ok(dispute, 201);
            }
            catch (DbUpdateException)
            {
                // Filtered unique index caught a second open dispute at the same moment.
                return ServiceResult<Dispute>.Fail(409, "dispute_open", "This line already has an open dispute.");
            }
        }

        // Buyer or coordinator lists the order's disputes.
        public async Task<ServiceResult<List<Dispute>>> ListAsync(long orderId, int actorId)
        {
            var order = await _orders.GetOrderAsync(orderId);
            if (order == null)
                return ServiceResult<List<Dispute>>.Fail(404, "order_not_found", "Order not found.");

            if (order.BuyerId != actorId && order.CoordinatorId != actorId)
                return ServiceResult<List<Dispute>>.Fail(403, "forbidden", "You cannot view this order.");

            var disputes = await _db.Disputes.AsNoTracking()
                .Where(d => d.ReceiptLine!.OrderId == orderId)
                .OrderBy(d => d.Id)
                .ToListAsync();

            return ServiceResult<List<Dispute>>.Ok(disputes);
        }

        // Coordinator resolves with the current ETag (If-Match).
        public async Task<ServiceResult<Dispute>> ResolveAsync(
            long orderId, long disputeId, string resolution, byte[]? ifMatch, int actorId)
        {
            var order = await _orders.GetOrderAsync(orderId);
            if (order == null)
                return ServiceResult<Dispute>.Fail(404, "order_not_found", "Order not found.");

            if (order.CoordinatorId != actorId)
                return ServiceResult<Dispute>.Fail(403, "forbidden", "Only the assigned coordinator can resolve disputes.");

            if (ifMatch == null)
                return ServiceResult<Dispute>.Fail(428, "precondition_required", "Send the If-Match header with the dispute ETag.");

            var dispute = await _db.Disputes
                .FirstOrDefaultAsync(d => d.Id == disputeId && d.ReceiptLine!.OrderId == orderId);

            if (dispute == null)
                return ServiceResult<Dispute>.Fail(404, "dispute_not_found", "Dispute not found for this order.");

            // Someone changed it after this ETag was read.
            if (!dispute.Version.SequenceEqual(ifMatch))
                return ServiceResult<Dispute>.Fail(412, "stale_etag", "The dispute was changed. Read it again.");

            if (dispute.Status == DisputeStatus.Resolved)
                return ServiceResult<Dispute>.Fail(409, "already_resolved", "This dispute is already resolved.");

            dispute.Status = DisputeStatus.Resolved;
            dispute.Resolution = resolution.Trim();
            dispute.ResolvedBy = actorId;
            dispute.ResolvedAtUtc = TrimToMilliseconds(DateTime.UtcNow);

            // Tell EF which version we expect, so SQL checks it during the update.
            _db.Entry(dispute).Property(d => d.Version).OriginalValue = ifMatch;

            try
            {
                await _db.SaveChangesAsync();
                return ServiceResult<Dispute>.Ok(dispute);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another coordinator saved first.
                return ServiceResult<Dispute>.Fail(412, "stale_etag", "The dispute was changed. Read it again.");
            }
        }

        private static DateTime TrimToMilliseconds(DateTime value)
        {
            return new DateTime(value.Ticks - value.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        }
    }
}