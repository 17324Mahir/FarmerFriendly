namespace HarvestBridge.BLL.DTOs.Marketplace
{
    public class FarmerLotDto : LotSummaryDto
    {
        public string PickupPoint { get; set; } = "";

        public string? PackingDetails { get; set; }

        public int OfferRevision { get; set; }

        public DateTime PublishedAtUtc { get; set; }

        public string Etag { get; set; } = "";
    }
}
