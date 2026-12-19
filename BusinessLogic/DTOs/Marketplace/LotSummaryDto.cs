namespace HarvestBridge.BLL.DTOs.Marketplace
{
    public class LotSummaryDto
    {
        public long LotId { get; set; }

        public long CropId { get; set; }

        public long GradeId { get; set; }

        public string CropName { get; set; } = "";

        public string GradeCode { get; set; } = "";

        public string FarmLabel { get; set; } = "";

        public long AvailableG { get; set; }

        public decimal PricePerKg { get; set; }

        public string PaymentTerm { get; set; } = "";

        public decimal? AdvancePercent { get; set; }

        public DateTime PickupStartUtc { get; set; }

        public DateTime PickupEndUtc { get; set; }

        public string PublicationState { get; set; } = "";
    }
}
