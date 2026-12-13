using System.Security.Claims;

namespace HarvestBridge.DAL.Model;

public sealed record CurrentActor(int UserId, int CooperativeId, string DisplayName, string Role)
{
    public const string CooperativeClaim = "harvestbridge:cooperative";
    public const string DisplayNameClaim = "harvestbridge:display-name";

    public static CurrentActor? From(ClaimsPrincipal principal)
    {
        var role = principal.FindFirst(ClaimTypes.Role)?.Value;
        var name = principal.FindFirst(DisplayNameClaim)?.Value;
        if (principal.Identity?.IsAuthenticated != true || name is null || role is null ||
            !int.TryParse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId) ||
            !int.TryParse(principal.FindFirst(CooperativeClaim)?.Value, out var cooperativeId))
            return null;
        return new CurrentActor(userId, cooperativeId, name, role);
    }
}
