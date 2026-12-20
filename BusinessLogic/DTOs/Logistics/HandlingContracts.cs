
using HarvestBridge.BLL.Services.Logistics;

namespace HarvestBridge.BLL.DTOs.Logistics;

public sealed class StorageIntakeDto
{
    public long ProfileId { get; set; }
    public StorageChecklistAnswer[] Answers { get; set; } = [];
}

public sealed class LogisticsEmptyBody { }

public sealed class PhysicalReturnDto
{
    public string Evidence { get; set; } = "";
}
