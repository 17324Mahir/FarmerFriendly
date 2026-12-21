using HarvestBridge.BLL.DTOs.Identity;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;

namespace HarvestBridge.BLL.Mappers;

public static class IdentityMapper
{
    public static AccountSummary ToAccountSummary(ApplicationUser user, string role) =>
        new(user.Id, user.DisplayName, role);

    public static ParticipantAccountSummary ToParticipantSummary(ApplicationUser user, string role) =>
        new(user.Id, user.DisplayName, user.Email ?? "", role, user.IsActive);

    public static ParticipantAccountSummary ToParticipantSummary(ManagedParticipant participant) =>
        new(participant.Id, participant.DisplayName, participant.Email, participant.Role, participant.IsActive);
}
