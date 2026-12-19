using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace HarvestBridge.BLL.DTOs.Marketplace
{
    public class CreateRequestDto
    {
        [JsonRequired]
        public long CropId { get; set; }

        [JsonRequired]
        public long GradeId { get; set; }

        [JsonRequired]
        public long RequestedG { get; set; }

        [Required]
        [StringLength(240)]
        public string Destination { get; set; } = "";

        [JsonRequired]
        public DateTime DeliveryStartUtc { get; set; }

        [JsonRequired]
        public DateTime DeliveryEndUtc { get; set; }

        public DateOnly? StorageFrom { get; set; }

        public DateOnly? StorageUntil { get; set; }

        public long[] LotIds { get; set; } = Array.Empty<long>();
    }
}
