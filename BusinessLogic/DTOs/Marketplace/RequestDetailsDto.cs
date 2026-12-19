namespace HarvestBridge.BLL.DTOs.Marketplace
{
    public class RequestDetailsDto : RequestSummaryDto
    {
        public string Destination { get; set; } = "";

        public DateOnly? StorageFrom { get; set; }

        public DateOnly? StorageUntil { get; set; }

        public long[] LotIds { get; set; } = Array.Empty<long>();

        public List<LotSummaryDto> Lots { get; set; } = new();
    }
}