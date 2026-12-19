using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HarvestBridge.DAL.Model
{
    [Table("Requests", Schema = "market")]
    public class BuyerRequest
    {
        [Key]
        public long Id { get; set; }

        public int CooperativeId { get; set; }

        public int BuyerId { get; set; }

        public int? AssignedCoordinatorId { get; set; }

        public long CropId { get; set; }

        public long GradeId { get; set; }

        public long RequestedG { get; set; }

        [Required(ErrorMessage = "Destination is required")]
        [StringLength(240)]
        public string Destination { get; set; } = "";

        public DateTime DeliveryStartUtc { get; set; }

        public DateTime DeliveryEndUtc { get; set; }

        public DateOnly? StorageFrom { get; set; }

        public DateOnly? StorageUntil { get; set; }

        [Required]
        [StringLength(24)]
        public string Status { get; set; } = "Open";

        public int Revision { get; set; } = 1;

        public DateTime SubmittedAtUtc { get; set; }

        public byte[] Version { get; set; } = Array.Empty<byte>();

        [ForeignKey(nameof(CooperativeId))]
        public Cooperative? Cooperative { get; set; }

        [ForeignKey(nameof(BuyerId))]
        public ApplicationUser? Buyer { get; set; }

        [ForeignKey(nameof(AssignedCoordinatorId))]
        public ApplicationUser? AssignedCoordinator { get; set; }

        public Grade? Grade { get; set; }
    }
}
