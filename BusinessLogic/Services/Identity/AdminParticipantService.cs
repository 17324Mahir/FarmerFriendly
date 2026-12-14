using System.Globalization;
using HarvestBridge.BLL.DTOs.Identity;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.Identity;

namespace HarvestBridge.BLL.Services.Identity;

public sealed class AdminParticipantService(AccountRepository accounts)
{
    public async Task<ParticipantAccountsPage> ListAsync(CurrentActor actor, int afterId, CancellationToken ct)
    {
        const int limit = 50;
        RequireAdmin(actor);
        var rows = await accounts.ListManagedAsync(actor.CooperativeId, afterId, limit + 1, ct);
        var items = rows.Take(limit).Select(ToSummary).ToArray();
        return new(items, rows.Count > limit ? items[^1].Id.ToString(CultureInfo.InvariantCulture) : null);
    }

    public async Task<(IdentityResult Result, ParticipantAccountSummary? Account)> CreateCoordinatorAsync(
        CurrentActor actor, CreateCoordinatorRequest request, CancellationToken ct)
    {
        RequireAdmin(actor);
        var email = request.Email.Trim();
        var user = new ApplicationUser
        {
            Email = email,
            UserName = email,
            DisplayName = request.DisplayName.Trim(),
            CooperativeId = actor.CooperativeId,
            IsActive = true,
            EmailConfirmed = true
        };
        var result = await accounts.RegisterAsync(user, request.Password, ParticipantRoles.Coordinator, ct);
        return (result, result.Succeeded
            ? new ParticipantAccountSummary(user.Id, user.DisplayName, email, ParticipantRoles.Coordinator, user.IsActive)
            : null);
    }

    public async Task<ParticipantAccountSummary> SetActiveAsync(CurrentActor actor, int id, bool active, CancellationToken ct)
    {
        RequireAdmin(actor);
        var account = await accounts.SetActiveAsync(actor.CooperativeId, id, active, ct)
            ?? throw new CommandException(404, "not_found", "Participant account not found.");
        return ToSummary(account);
    }

    private static ParticipantAccountSummary ToSummary(ManagedParticipant account) =>
        new(account.Id, account.DisplayName, account.Email, account.Role, account.IsActive);

    private static void RequireAdmin(CurrentActor actor)
    {
        if (actor.Role != ParticipantRoles.Admin)
            throw new CommandException(403, "forbidden", "Access denied.");
    }
}
