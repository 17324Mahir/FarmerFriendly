using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.DAL.Repositories;

public sealed class AccountRepository(HarvestBridgeDbContext db, UserManager<ApplicationUser> users)
{
    public async Task<IdentityResult> RegisterAsync(
        ApplicationUser user, string password, string role, CancellationToken ct)
    {
        try
        {
            return await CreateWithRoleAsync(user, password, role, null, ct);
        }
        catch (DbUpdateException)
        {
            // Another registration can commit between Identity's uniqueness check and its insert.
            var normalizedEmail = users.NormalizeEmail(user.Email);
            if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalizedEmail, ct))
                return IdentityResult.Failed(users.ErrorDescriber.DuplicateEmail(user.Email!));

            throw;
        }
    }

    public async Task<IdentityResult> CreateWithRoleAsync(ApplicationUser user, string password, string role,
        Func<HarvestBridgeDbContext, CancellationToken, Task>? assignStaff, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
            return created;

        var assigned = await users.AddToRoleAsync(user, role);
        if (!assigned.Succeeded)
            return assigned;

        if (assignStaff is not null)
        {
            await assignStaff(db, ct);
            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
        return IdentityResult.Success;
    }

    public async Task<bool> CanProvisionAsync(CancellationToken ct) =>
        await db.Database.SqlQueryRaw<int>(
            "SELECT CASE WHEN IS_ROLEMEMBER('db_owner') = 1 OR IS_ROLEMEMBER('HarvestBridgeProvisioner') = 1 THEN 1 ELSE 0 END AS [Value]")
            .SingleAsync(ct) == 1;

    public Task<ApplicationUser?> FindByEmailAsync(string email) => users.FindByEmailAsync(email);

    public Task<IList<string>> GetRolesAsync(ApplicationUser user) => users.GetRolesAsync(user);

    public async Task<bool> IsSessionCurrentAsync(CurrentActor actor, string stamp, CancellationToken ct)
    {
        var current = await (
            from user in db.Users
            join member in db.UserRoles on user.Id equals member.UserId
            join role in db.Roles on member.RoleId equals role.Id
            where user.Id == actor.UserId && user.IsActive
            select new { user.SecurityStamp, user.CooperativeId, user.DisplayName, Role = role.Name }
        ).SingleOrDefaultAsync(ct);

        return current is not null && current.SecurityStamp == stamp && current.Role == actor.Role &&
            current.CooperativeId == actor.CooperativeId && current.DisplayName == actor.DisplayName;
    }
}
