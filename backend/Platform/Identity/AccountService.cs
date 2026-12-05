using HarvestBridge.Api.Platform.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Platform.Identity;

public sealed class AccountService(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    HarvestBridgeDbContext db)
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

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var created = await users.CreateAsync(user, request.Password);
            if (!created.Succeeded)
                return (created, null);

            var assigned = await users.AddToRoleAsync(user, request.Role);
            if (!assigned.Succeeded)
                return (assigned, null);

            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another registration can commit between Identity's uniqueness check and its insert.
            var normalizedEmail = users.NormalizeEmail(email);
            if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken))
                return (IdentityResult.Failed(users.ErrorDescriber.DuplicateEmail(email)), null);

            throw;
        }

        return (IdentityResult.Success, new AccountSummary(user.Id, user.DisplayName, request.Role));
    }

    public async Task<AccountSummary?> LoginAsync(LoginRequest request)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive)
            return null;

        var roles = await users.GetRolesAsync(user);
        if (roles.Count != 1 || !ParticipantRoles.All.Contains(roles[0]))
            return null;

        var result = await signIn.PasswordSignInAsync(user, request.Password,
            isPersistent: false, lockoutOnFailure: true);
        return result.Succeeded ? new AccountSummary(user.Id, user.DisplayName, roles[0]) : null;
    }

    public Task LogoutAsync() => signIn.SignOutAsync();
}
