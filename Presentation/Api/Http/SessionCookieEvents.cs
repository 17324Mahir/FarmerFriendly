using System.Security.Claims;
using HarvestBridge.BLL.Services.Identity;
using HarvestBridge.DAL.Model;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace HarvestBridge.Http;

public sealed class SessionCookieEvents(AccountService accounts, IOptions<IdentityOptions> options)
    : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal!;
        var actor = CurrentActor.From(principal);
        var stamp = principal.FindFirstValue(options.Value.ClaimsIdentity.SecurityStampClaimType);
        if (actor is not null && stamp is not null &&
            await accounts.IsSessionCurrentAsync(actor, stamp, context.HttpContext.RequestAborted))
            return;

        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context) =>
        ApiProblems.WriteAsync(context.HttpContext, 401, "authentication_required", "Sign in to continue.");

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context) =>
        ApiProblems.WriteAsync(context.HttpContext, 403, "forbidden", "Access denied.");
}
