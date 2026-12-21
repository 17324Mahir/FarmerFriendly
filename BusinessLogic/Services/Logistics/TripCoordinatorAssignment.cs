
using System.Globalization;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace HarvestBridge.BLL.Services.Logistics;

public interface ITripCoordinatorAssignment
{
    Task<int> ResolveAsync(
        HarvestBridgeDbContext db,
        Provider provider,
        CancellationToken ct);
}

// The operator cannot choose the trusted coordinator in the HTTP body.
public sealed class TripCoordinatorAssignment(
    IConfiguration configuration) : ITripCoordinatorAssignment
{
    public async Task<int> ResolveAsync(
        HarvestBridgeDbContext db,
        Provider provider,
        CancellationToken ct)
    {
        var candidates =
            from user in db.Users
            join membership in db.UserRoles on user.Id equals membership.UserId
            join role in db.Roles on membership.RoleId equals role.Id
            where user.IsActive &&
                  user.CooperativeId == provider.CooperativeId &&
                  role.Name == ParticipantRoles.Coordinator
            select user.Id;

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
                !await candidates.AnyAsync(value => value == id, ct))
            {
                throw CapacityRules.Conflict(
                    "The configured trip coordinator is unavailable.",
                    "coordinator_assignment");
            }

            return id;
        }

        var ids = await candidates
            .Distinct()
            .Take(2)
            .ToArrayAsync(ct);

        if (ids.Length != 1)
        {
            throw CapacityRules.Conflict(
                "A trip coordinator must be assigned before publishing capacity.",
                "coordinator_assignment");
        }

        return ids[0];
    }
}
