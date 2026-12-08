using HarvestBridge.Infrastructure.EF;

namespace HarvestBridge.Application.Services
{
    // Demo stand-in for the Logistics module, used only for testing settlement.
    public class DemoLogisticsService
    {
        private readonly AppDbContext _db;
        private readonly DemoOrderReader _orders;
        private readonly IAdvanceGate _gate;

        public DemoLogisticsService(AppDbContext db, DemoOrderReader orders, IAdvanceGate gate)
        {
            _db = db;
            _orders = orders;
            _gate = gate;
        }

        // Collection: the advance gate and the collection commit together.
        public async Task<ServiceResult<string>> CollectAsync(long orderLineId)
        {
            var line = await _orders.GetLineAsync(orderLineId);
            if (line == null)
                return ServiceResult<string>.Fail(404, "line_not_found", "Order line not found.");

            await using var tx = await _db.Database.BeginTransactionAsync();
            await _orders.LockOrderAsync(line.OrderId);

            var gate = await _gate.EnsureCollectableAsync(orderLineId);
            if (!gate.IsSuccess)
                return ServiceResult<string>.Fail(gate.StatusCode, gate.ErrorCode!, gate.Message!);

            await _orders.MarkCollectedAsync(orderLineId);
            await tx.CommitAsync();

            return ServiceResult<string>.Ok($"Line {orderLineId} collected.");
        }

        // Dispatch: the truck leaves with the booked grams.
        public async Task<ServiceResult<string>> DispatchAsync(long orderLineId)
        {
            var line = await _orders.GetLineAsync(orderLineId);
            if (line == null)
                return ServiceResult<string>.Fail(404, "line_not_found", "Order line not found.");

            if (!line.IsCollected)
                return ServiceResult<string>.Fail(409, "not_collected", "Collect the line before dispatch.");

            if (line.DispatchedG != null)
                return ServiceResult<string>.Fail(409, "already_dispatched", "This line is already dispatched.");

            await _orders.MarkDispatchedAsync(orderLineId);
            return ServiceResult<string>.Ok($"Line {orderLineId} dispatched with {line.BookedG} g.");
        }
    }
}