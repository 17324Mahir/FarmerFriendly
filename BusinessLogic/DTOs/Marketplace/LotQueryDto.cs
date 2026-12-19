using System.ComponentModel.DataAnnotations;

namespace HarvestBridge.BLL.DTOs.Marketplace
{
    public class LotQueryDto
    {
        [Range(typeof(long), "1", "9223372036854775807")]
        public long? CropId { get; set; }

        [Range(typeof(long), "1", "9223372036854775807")]
        public long? GradeId { get; set; }

        [StringLength(64)]
        public string? PickupFromUtc { get; set; }

        [StringLength(64)]
        public string? PickupUntilUtc { get; set; }

        [StringLength(512)]
        public string? Cursor { get; set; }
    }
}
