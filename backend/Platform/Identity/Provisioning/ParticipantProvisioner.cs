using System.ComponentModel.DataAnnotations;
using HarvestBridge.Api.Platform.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.Api.Platform.Identity.Provisioning;

public sealed record VerifiedParticipant(string Role, string Email, string DisplayName, long? ProviderId);
public sealed class ProvisioningException(string message) : Exception(message);

public interface IProviderStaffProvisioning
{
    // Use the caller's active transaction, verify provider/cooperative and kind. Drivers and transport
    // operators need a transport provider; storage operators need a storage provider. Do not commit.
    Task AssignAsync(HarvestBridgeDbContext db, int cooperativeId, long providerId, int userId, string role,
        CancellationToken ct);
}

public sealed class ParticipantProvisioner(HarvestBridgeDbContext db, UserManager<ApplicationUser> users,
    IServiceProvider services)
{
    public async Task<int> CreateAsync(VerifiedParticipant account, string password, CancellationToken ct = default)
    {
        var email = account.Email.Trim();
        var displayName = account.DisplayName.Trim();
        if (email.Length is 0 or > 256 || !new EmailAddressAttribute().IsValid(email) || displayName.Length is 0 or > 120)
            throw new ProvisioningException("Supply a valid email and a display name of up to 120 characters.");
        if (account.Role is not (ParticipantRoles.Coordinator or ParticipantRoles.TransportOperator
            or ParticipantRoles.StorageOperator or ParticipantRoles.Driver))
            throw new ProvisioningException("Choose Coordinator, TransportOperator, StorageOperator or Driver.");
        bool needsProvider = account.Role != ParticipantRoles.Coordinator;
        if (needsProvider && account.ProviderId is not > 0 || !needsProvider && account.ProviderId.HasValue)
            throw new ProvisioningException("Supply a positive provider ID only for an operator or driver.");
        if (string.IsNullOrWhiteSpace(password) || password.Length > 256)
            throw new ProvisioningException("Supply an initial password of up to 256 characters.");

        // The permission belongs to the database principal, independently of any application account,
        // role claim, command-line switch or browser session. Run with a deployment identity.
        var authorized = await db.Database.SqlQueryRaw<int>(
            "SELECT CASE WHEN IS_ROLEMEMBER('db_owner') = 1 OR IS_ROLEMEMBER('HarvestBridgeProvisioner') = 1 THEN 1 ELSE 0 END AS [Value]")
            .SingleAsync(ct);
        if (authorized != 1)
            throw new ProvisioningException("The database principal must belong to db_owner or HarvestBridgeProvisioner.");
        var staff = needsProvider
            ? services.GetService<IProviderStaffProvisioning>() ??
              throw new ProvisioningException("The Logistics provider membership adapter is required for this role.")
            : null;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var user = new ApplicationUser
        {
            Email = email, UserName = email, DisplayName = displayName, IsActive = true, EmailConfirmed = true,
            CooperativeId = Cooperative.PilotId
        };
        RequireSuccess(await users.CreateAsync(user, password));
        RequireSuccess(await users.AddToRoleAsync(user, account.Role));
        if (staff is not null)
            await staff.AssignAsync(db, user.CooperativeId, account.ProviderId!.Value, user.Id, account.Role, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return user.Id;
    }

    private static void RequireSuccess(IdentityResult result)
    {
        if (result.Succeeded) return;
        var errors = result.Errors.Select(e => e.Code).Distinct().ToArray();
        throw new ProvisioningException("Identity rejected the account (" + string.Join(", ", errors) + ").");
    }
}
