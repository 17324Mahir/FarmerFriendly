using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HarvestBridge.DAL.Model
{
    [Table("Grades", Schema = "market")]
    public class Grade
    {
        [Key]
        public long Id { get; set; }

        public long CropId { get; set; }

        [Required(ErrorMessage = "Grade code is required")]
        [StringLength(24)]
        public string Code { get; set; } = "";

        public bool IsActive { get; set; } = true;

        [ForeignKey(nameof(CropId))]
        public Crop? Crop { get; set; }
    }
}