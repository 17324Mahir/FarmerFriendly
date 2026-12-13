using System.Security.Claims;
using HarvestBridge.DAL.Model;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace HarvestBridge.BLL.Services.Identity;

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
