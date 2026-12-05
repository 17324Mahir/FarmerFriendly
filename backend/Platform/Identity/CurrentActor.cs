using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace HarvestBridge.Api.Platform.Identity;

public sealed record CurrentActor(int UserId, int CooperativeId, string DisplayName, string Role)
{
    internal const string CooperativeClaim = "harvestbridge:cooperative";
    internal const string DisplayNameClaim = "harvestbridge:display-name";

    public static CurrentActor? From(ClaimsPrincipal principal)
    {
        var role = principal.FindFirstValue(ClaimTypes.Role);
        var name = principal.FindFirstValue(DisplayNameClaim);
        if (principal.Identity?.IsAuthenticated != true || name is null || role is null ||
            !int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
            !int.TryParse(principal.FindFirstValue(CooperativeClaim), out var cooperativeId))
            return null;
        return new CurrentActor(userId, cooperativeId, name, role);
    }
}

public sealed class ActorClaimsFactory(UserManager<ApplicationUser> users, RoleManager<IdentityRole<int>> roles,
    IOptions<IdentityOptions> options) : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole<int>>(users, roles, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(CurrentActor.CooperativeClaim, user.CooperativeId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        identity.AddClaim(new Claim(CurrentActor.DisplayNameClaim, user.DisplayName));
        return identity;
    }
}
