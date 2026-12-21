using HarvestBridge.BLL.DTOs.Identity;
using HarvestBridge.BLL.Mappers;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.Identity;

namespace HarvestBridge.BLL.Services.Identity;

public sealed class AccountService(AccountRepository accounts, SignInManager<ApplicationUser> signIn)
{
    public async Task<(IdentityResult Result, AccountSummary? Account)> RegisterAsync(
        RegisterAccountRequest request, CancellationToken cancellationToken)
    {
        if (!ParticipantRoles.IsPublic(request.Role))
        {
            return (IdentityResult.Failed(new IdentityError
            {
                Code = "InvalidRole",
                Description = "Choose Farmer or Buyer for a public account."
            }), null);
        }

        var email = request.Email.Trim();
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            DisplayName = request.DisplayName.Trim(),
            CooperativeId = Cooperative.PilotId,
            IsActive = true
        };

        var created = await accounts.RegisterAsync(user, request.Password, request.Role, cancellationToken);
        return (created, created.Succeeded ? IdentityMapper.ToAccountSummary(user, request.Role) : null);
    }

    public async Task<AccountSummary?> LoginAsync(LoginRequest request)
    {
        var user = await accounts.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive)
            return null;

        var roles = await accounts.GetRolesAsync(user);
        if (roles.Count != 1 || !ParticipantRoles.All.Contains(roles[0]))
            return null;

        var result = await signIn.PasswordSignInAsync(user, request.Password,
            isPersistent: false, lockoutOnFailure: true);
        return result.Succeeded ? IdentityMapper.ToAccountSummary(user, roles[0]) : null;
    }

    public Task<bool> IsSessionCurrentAsync(CurrentActor actor, string stamp, CancellationToken ct) =>
        accounts.IsSessionCurrentAsync(actor, stamp, ct);

    public Task LogoutAsync() => signIn.SignOutAsync();
}
