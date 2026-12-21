
using HarvestBridge.BLL.Services.Identity.Provisioning;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;

namespace HarvestBridge.BLL.Services.Logistics;

public sealed class ProviderStaffProvisioning : IProviderStaffProvisioning
{
    public async Task AssignAsync(
        HarvestBridgeDbContext db,
        int cooperativeId,
        long providerId,
        int userId,
        string role,
        CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException(
                "Provider membership requires the provisioning transaction.");

        var kind = role switch
        {
            ParticipantRoles.TransportOperator or ParticipantRoles.Driver => "Transport",
            ParticipantRoles.StorageOperator => "Storage",
            _ => throw new ProvisioningException(
                "Only operators and drivers can receive provider membership.")
        };

        var provider = await db.Providers.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == providerId, ct);

        if (provider is null ||
            !provider.IsActive ||
            provider.CooperativeId != cooperativeId ||
            provider.Kind != kind)
        {
            throw new ProvisioningException(
                "Choose an active provider of the correct kind in the participant's cooperative.");
        }

        var eligible = await (
            from user in db.Users
            join membership in db.UserRoles on user.Id equals membership.UserId
            join identityRole in db.Roles on membership.RoleId equals identityRole.Id
            where user.Id == userId &&
                  user.IsActive &&
                  user.CooperativeId == cooperativeId &&
                  identityRole.Name == role
            select user.Id
        ).AnyAsync(ct);

        if (!eligible)
            throw new ProvisioningException(
                "Provider membership requires the participant's current verified role and cooperative.");

        if (db.ProviderStaff.Local.Any(s =>
                s.ProviderId == providerId && s.UserId == userId) ||
            await db.ProviderStaff.AnyAsync(
                s => s.ProviderId == providerId && s.UserId == userId, ct))
        {
            return;
        }

        db.ProviderStaff.Add(new ProviderStaff
        {
            ProviderId = providerId,
            UserId = userId
        });

        // AccountRepository saves this membership and commits it
        // with the new Identity account.
    }
}
