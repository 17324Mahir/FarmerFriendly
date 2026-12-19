using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HarvestBridge.DAL.Model
{
    [Table("LotAllocations", Schema = "market")]
    public class LotAllocation
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.None)]
        public long OrderLineId { get; set; }

        public long LotId { get; set; }

        public long AllocatedG { get; set; }

        [Required]
        [StringLength(24)]
        public string State { get; set; } = "Reserved";

        public DateTime UpdatedAtUtc { get; set; }

        public OrderLine? OrderLine { get; set; }

        public Lot? Lot { get; set; }
    }
}