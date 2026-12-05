using HarvestBridge.Api.Platform.Persistence;
using Microsoft.AspNetCore.Identity;

namespace HarvestBridge.Api.Platform.Identity;

public sealed class ApplicationUser : IdentityUser<int>
{
    public required string DisplayName { get; set; }
    public int CooperativeId { get; set; } = Cooperative.PilotId;
    public bool IsActive { get; set; } = true;
}
