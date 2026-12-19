using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HarvestBridge.DAL.Model
{
    [Table("Lots", Schema = "market")]
    public class Lot
    {
        [Key]
        public long Id { get; set; }

        public int CooperativeId { get; set; }

        public int FarmerId { get; set; }

        public long CropId { get; set; }

        public long GradeId { get; set; }

        public long AvailableG { get; set; }

        public decimal PricePerKg { get; set; }

        [Required(ErrorMessage = "Payment term is required")]
        [StringLength(24)]
        public string PaymentTerm { get; set; } = "";

        public decimal? AdvancePercent { get; set; }

        [Required(ErrorMessage = "Pickup point is required")]
        [StringLength(240)]
        public string PickupPoint { get; set; } = "";

        public DateTime PickupStartUtc { get; set; }

        public DateTime PickupEndUtc { get; set; }

        [StringLength(240)]
        public string? PackingDetails { get; set; }

        [Required]
        [StringLength(24)]
        public string PublicationState { get; set; } = "Published";

        public int OfferRevision { get; set; } = 1;

        public DateTime PublishedAtUtc { get; set; }

        public byte[] Version { get; set; } = Array.Empty<byte>();

        [ForeignKey(nameof(CooperativeId))]
        public Cooperative? Cooperative { get; set; }

        [ForeignKey(nameof(FarmerId))]
        public ApplicationUser? Farmer { get; set; }

        public Grade? Grade { get; set; }
    }
}