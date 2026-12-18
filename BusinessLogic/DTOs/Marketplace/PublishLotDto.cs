using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace HarvestBridge.BLL.DTOs.Marketplace
{
    public class PublishLotDto
    {
        [JsonRequired]
        public long CropId { get; set; }

        [JsonRequired]
        public long GradeId { get; set; }

        [JsonRequired]
        public long AvailableG { get; set; }

        [JsonRequired]
        public decimal PricePerKg { get; set; }

        [Required(ErrorMessage = "Payment term is required")]
        [StringLength(24)]
        public string PaymentTerm { get; set; } = "";

        public decimal? AdvancePercent { get; set; }

        [Required(ErrorMessage = "Pickup point is required")]
        [StringLength(240)]
        public string PickupPoint { get; set; } = "";

        [JsonRequired]
        public DateTime PickupStartUtc { get; set; }

        [JsonRequired]
        public DateTime PickupEndUtc { get; set; }

        [StringLength(240)]
        public string? PackingDetails { get; set; }
    }
}
