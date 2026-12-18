using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HarvestBridge.DAL.Model
{
    [Table("Crops", Schema = "market")]
    public class Crop
    {
        [Key]
        public long Id { get; set; }

        [Required(ErrorMessage = "Crop name is required")]
        [StringLength(80)]
        public string Name { get; set; } = "";

        public bool IsActive { get; set; } = true;
    }
}