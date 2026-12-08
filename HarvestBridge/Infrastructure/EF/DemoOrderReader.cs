using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Infrastructure.EF
{
    // Row shape of demo.Orders
    public class OrderInfo
    {
        public long Id { get; set; }
        public int CooperativeId { get; set; }
        public int BuyerId { get; set; }
        public int CoordinatorId { get; set; }
        public string Status { get; set; } = "";
        public DateTime ConfirmedAtUtc { get; set; }
    }

    // Row shape of demo.OrderLines
    public class OrderLineInfo
    {
        public long Id { get; set; }
        public long OrderId { get; set; }
        public string FarmLabel { get; set; } = "";
        public long BookedG { get; set; }
        public decimal PricePerKg { get; set; }
        public string PaymentTerm { get; set; } = "";
        public decimal? AdvancePercent { get; set; }
        public decimal FreightShare { get; set; }
        public decimal StorageShare { get; set; }
        public decimal AdvanceRequired { get; set; }
        public bool IsCollected { get; set; }
        public long? DispatchedG { get; set; }
    }

    // Reads order data from the demo tables with plain SQL.
    // When the real Sales tables exist, only this class needs to change.
    public class DemoOrderReader
    {
        private readonly AppDbContext _db;

        public DemoOrderReader(AppDbContext db)
        {
            _db = db;
        }

        public Task<OrderInfo?> GetOrderAsync(long orderId)
        {
            return _db.Database.SqlQuery<OrderInfo>(
                $"SELECT Id, CooperativeId, BuyerId, CoordinatorId, Status, ConfirmedAtUtc FROM demo.Orders WHERE Id = {orderId}")
                .FirstOrDefaultAsync();
        }

        public Task<List<OrderLineInfo>> GetLinesAsync(long orderId)
        {
            return _db.Database.SqlQuery<OrderLineInfo>(
                $"SELECT Id, OrderId, FarmLabel, BookedG, PricePerKg, PaymentTerm, AdvancePercent, FreightShare, StorageShare, AdvanceRequired, IsCollected, DispatchedG FROM demo.OrderLines WHERE OrderId = {orderId}")
                .ToListAsync();
        }

        // Locks the order row until the transaction ends,
        // so two money actions on the same order run one after another.
        public Task<int> LockOrderAsync(long orderId)
        {
            return _db.Database.ExecuteSqlAsync(
                $"SELECT Id FROM demo.Orders WITH (UPDLOCK, HOLDLOCK) WHERE Id = {orderId}");
        }

        public Task<OrderLineInfo?> GetLineAsync(long orderLineId)
        {
            return _db.Database.SqlQuery<OrderLineInfo>(
                $"SELECT Id, OrderId, FarmLabel, BookedG, PricePerKg, PaymentTerm, AdvancePercent, FreightShare, StorageShare, AdvanceRequired, IsCollected, DispatchedG FROM demo.OrderLines WHERE Id = {orderLineId}")
                .FirstOrDefaultAsync();
        }

        // Demo stand-in for the Logistics collection milestone.
        public Task<int> MarkCollectedAsync(long orderLineId)
        {
            return _db.Database.ExecuteSqlAsync(
                $"UPDATE demo.OrderLines SET IsCollected = 1 WHERE Id = {orderLineId}");
        }

        // Demo stand-in for the Logistics dispatch milestone (dispatches the booked grams).
        public Task<int> MarkDispatchedAsync(long orderLineId)
        {
            return _db.Database.ExecuteSqlAsync(
                $"UPDATE demo.OrderLines SET DispatchedG = BookedG WHERE Id = {orderLineId}");
        }

        // Demo stand-in for the Sales order status change.
        public Task<int> SetOrderStatusAsync(long orderId, string status)
        {
            return _db.Database.ExecuteSqlAsync(
                $"UPDATE demo.Orders SET Status = {status} WHERE Id = {orderId}");
        }
    }
}