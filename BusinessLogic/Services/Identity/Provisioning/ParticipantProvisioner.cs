using System.ComponentModel.DataAnnotations;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.BLL.Services.Identity.Provisioning;

public sealed record VerifiedParticipant(string Role, string Email, string DisplayName, long? ProviderId);
public sealed class ProvisioningException(string message) : Exception(message);

public interface IProviderStaffProvisioning
{
    // Use the caller's active transaction, verify provider/cooperative and kind. Drivers and transport
    // operators need a transport provider; storage operators need a storage provider. Do not commit.
    Task AssignAsync(HarvestBridgeDbContext db, int cooperativeId, long providerId, int userId, string role,
        CancellationToken ct);
}

public sealed class ParticipantProvisioner(AccountRepository accounts, IServiceProvider services)
{
    public async Task<int> CreateAsync(VerifiedParticipant account, string password, CancellationToken ct = default)
    {
        var email = account.Email.Trim();
        var displayName = account.DisplayName.Trim();
        if (email.Length is 0 or > 256 || !new EmailAddressAttribute().IsValid(email) || displayName.Length is 0 or > 120)
            throw new ProvisioningException("Supply a valid email and a display name of up to 120 characters.");
        if (account.Role is not (ParticipantRoles.Admin or ParticipantRoles.Coordinator or ParticipantRoles.TransportOperator
            or ParticipantRoles.StorageOperator or ParticipantRoles.Driver))
            throw new ProvisioningException("Choose Admin, Coordinator, TransportOperator, StorageOperator or Driver.");
        bool needsProvider = account.Role is ParticipantRoles.TransportOperator or ParticipantRoles.StorageOperator
            or ParticipantRoles.Driver;
        if (needsProvider && account.ProviderId is not > 0 || !needsProvider && account.ProviderId.HasValue)
            throw new ProvisioningException("Supply a positive provider ID only for an operator or driver.");
        if (string.IsNullOrWhiteSpace(password) || password.Length > 256)
            throw new ProvisioningException("Supply an initial password of up to 256 characters.");

        // The permission belongs to the database principal, independently of any application account,
        // role claim, command-line switch or browser session. Run with a deployment identity.
        if (!await accounts.CanProvisionAsync(ct))
            throw new ProvisioningException("The database principal must belong to db_owner or HarvestBridgeProvisioner.");
        var staff = needsProvider
            ? services.GetService<IProviderStaffProvisioning>() ??
              throw new ProvisioningException("The Logistics provider membership adapter is required for this role.")
            : null;
        var user = new ApplicationUser
        {
            Email = email, UserName = email, DisplayName = displayName, IsActive = true, EmailConfirmed = true,
            CooperativeId = Cooperative.PilotId
        };
        RequireSuccess(await accounts.CreateWithRoleAsync(user, password, account.Role,
            staff is null ? null : (db, token) =>
                staff.AssignAsync(db, user.CooperativeId, account.ProviderId!.Value, user.Id, account.Role, token), ct));
        return user.Id;
    }

    private static void RequireSuccess(IdentityResult result)
    {
        if (result.Succeeded) return;
        var errors = result.Errors.Select(e => e.Code).Distinct().ToArray();
        throw new ProvisioningException("Identity rejected the account (" + string.Join(", ", errors) + ").");
    }
}
