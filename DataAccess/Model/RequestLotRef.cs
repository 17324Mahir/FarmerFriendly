using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations.Schema;

namespace HarvestBridge.DAL.Model
{
    [Table("RequestLotRefs", Schema = "market")]
    [PrimaryKey(nameof(RequestId), nameof(LotId))]
    public class RequestLotRef
    {
        public long RequestId { get; set; }

        public long LotId { get; set; }

        [ForeignKey(nameof(RequestId))]
        public BuyerRequest? Request { get; set; }

        [ForeignKey(nameof(LotId))]
        public Lot? Lot { get; set; }
    }
}
