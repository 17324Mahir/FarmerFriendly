namespace HarvestBridge.BLL.DTOs.Marketplace
{
    public class RequestSummaryDto
    {
        public long RequestId { get; set; }

        public long CropId { get; set; }

        public long GradeId { get; set; }

        public string CropName { get; set; } = "";

        public string GradeCode { get; set; } = "";

        public long RequestedG { get; set; }

        public DateTime DeliveryStartUtc { get; set; }

        public DateTime DeliveryEndUtc { get; set; }

        public string Status { get; set; } = "";

        public int Revision { get; set; }

        public int? AssignedCoordinatorId { get; set; }

        public DateTime SubmittedAtUtc { get; set; }

        public string Etag { get; set; } = "";
    }
}