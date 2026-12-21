using HarvestBridge.BLL.Services.Identity.Provisioning;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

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
        var data = new LogisticsRepository(db);
        if (!data.HasActiveTransaction)
            throw new InvalidOperationException(
                "Provider membership requires the provisioning transaction.");

        var kind = role switch
        {
            ParticipantRoles.TransportOperator or ParticipantRoles.Driver => "Transport",
            ParticipantRoles.StorageOperator => "Storage",
            _ => throw new ProvisioningException(
                "Only operators and drivers can receive provider membership.")
        };

        var provider = await data.FindProviderAsync(providerId, ct);

        if (provider is null ||
            !provider.IsActive ||
            provider.CooperativeId != cooperativeId ||
            provider.Kind != kind)
        {
            throw new ProvisioningException(
                "Choose an active provider of the correct kind in the participant's cooperative.");
        }

        var eligible = await data.HasActiveRoleAsync(userId, cooperativeId, role, ct);

        if (!eligible)
            throw new ProvisioningException(
                "Provider membership requires the participant's current verified role and cooperative.");

        await data.AddProviderStaffAsync(providerId, userId, ct);

        // AccountRepository saves this membership and commits it
        // with the new Identity account.
    }
}
