using HarvestBridge.Domain.Enums;
using HarvestBridge.Infrastructure.EF;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Application.Services
{
    // Contract exposed to Logistics: may this line be collected?
    public interface IAdvanceGate
    {
        // Call inside the caller's transaction, after locking the order.
        Task<ServiceResult<bool>> EnsureCollectableAsync(long orderLineId);
    }

    public class AdvanceGate : IAdvanceGate
    {
        private readonly AppDbContext _db;
        private readonly DemoOrderReader _orders;

        public AdvanceGate(AppDbContext db, DemoOrderReader orders)
        {
            _db = db;
            _orders = orders;
        }

        public async Task<ServiceResult<bool>> EnsureCollectableAsync(long orderLineId)
        {
            var line = await _orders.GetLineAsync(orderLineId);
            if (line == null)
                return ServiceResult<bool>.Fail(404, "line_not_found", "Order line not found.");

            var order = await _orders.GetOrderAsync(line.OrderId);
            if (order == null || order.Status != "Confirmed")
                return ServiceResult<bool>.Fail(409, "order_not_active", "The order is not in an active confirmed state.");

            if (line.IsCollected)
                return ServiceResult<bool>.Fail(409, "already_collected", "This line is already collected.");

            // Sum recorded advances for this exact line.
            var paid = await _db.Payments
                .Where(p => p.Kind == PaymentKind.Advance && p.OrderLineId == orderLineId)
                .SumAsync(p => p.Amount);

            // COD has 0 required, so it always passes.
            if (paid < line.AdvanceRequired)
                return ServiceResult<bool>.Fail(409, "advance_unpaid",
                    $"Advance paid {paid:0.00} of required {line.AdvanceRequired:0.00}.");

            return ServiceResult<bool>.Ok(true);
        }
    }
}