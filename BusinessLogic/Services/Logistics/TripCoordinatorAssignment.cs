using System.Globalization;

using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.Extensions.Configuration;

namespace HarvestBridge.BLL.Services.Logistics;

public interface ITripCoordinatorAssignment
{
    Task<int> ResolveAsync(
        LogisticsRepository data,
        Provider provider,
        CancellationToken ct);
}

// The operator cannot choose the trusted coordinator in the HTTP body.
public sealed class TripCoordinatorAssignment(
    IConfiguration configuration) : ITripCoordinatorAssignment
{
    public async Task<int> ResolveAsync(
        LogisticsRepository data,
        Provider provider,
        CancellationToken ct)
    {
        var configured = configuration[
            "Logistics:CoordinatorByProvider:" +
            provider.Id.ToString(CultureInfo.InvariantCulture)];

        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (!int.TryParse(
                    configured,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var id) ||
                !await data.HasActiveRoleAsync(
                    id, provider.CooperativeId, ParticipantRoles.Coordinator, ct))
            {
                throw CapacityRules.Conflict(
                    "The configured trip coordinator is unavailable.",
                    "coordinator_assignment");
            }

            return id;
        }

        var ids = await data.ListActiveUserIdsAsync(
            provider.CooperativeId, ParticipantRoles.Coordinator, 2, ct);

        if (ids.Length != 1)
        {
            throw CapacityRules.Conflict(
                "A trip coordinator must be assigned before publishing capacity.",
                "coordinator_assignment");
        }

        return ids[0];
    }
}
