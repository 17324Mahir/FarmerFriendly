using HarvestBridge.Api.Platform.Http;
using HarvestBridge.Api.Platform.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Security.Claims;

namespace HarvestBridge.Api.Platform.Identity;

public sealed class SessionCookieEvents(HarvestBridgeDbContext db, IOptions<IdentityOptions> options)
    : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal!;
        var actor = CurrentActor.From(principal);
        var stamp = principal.FindFirstValue(options.Value.ClaimsIdentity.SecurityStampClaimType);
        if (actor is not null && stamp is not null)
        {
            var current = await (
                from user in db.Users
                join member in db.UserRoles on user.Id equals member.UserId
                join role in db.Roles on member.RoleId equals role.Id
                where user.Id == actor.UserId && user.IsActive
                select new { user.SecurityStamp, user.CooperativeId, user.DisplayName, Role = role.Name }
            ).SingleOrDefaultAsync(context.HttpContext.RequestAborted);
            if (current is not null && current.SecurityStamp == stamp && current.Role == actor.Role
                && current.CooperativeId == actor.CooperativeId && current.DisplayName == actor.DisplayName)
                return;
        }
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context) =>
        ApiProblems.WriteAsync(context.HttpContext, 401, "authentication_required", "Sign in to continue.");

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context) =>
        ApiProblems.WriteAsync(context.HttpContext, 403, "forbidden", "Access denied.");
}
