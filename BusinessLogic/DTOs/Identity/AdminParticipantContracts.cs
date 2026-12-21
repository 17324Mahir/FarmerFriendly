using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace HarvestBridge.BLL.DTOs.Identity;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateCoordinatorRequest(
    [Required, MaxLength(120)] string DisplayName,
    [Required, EmailAddress, MaxLength(256)] string Email,
    [Required, MaxLength(256)] string Password);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateParticipantStatusRequest([property: JsonRequired] bool IsActive);

public sealed record ParticipantAccountSummary(int Id, string DisplayName, string Email, string Role, bool IsActive);

public sealed record ParticipantAccountsPage(IReadOnlyList<ParticipantAccountSummary> Items, string? NextCursor);
