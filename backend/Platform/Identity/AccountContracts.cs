using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace HarvestBridge.Api.Platform.Identity;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RegisterAccountRequest(
    [Required, MaxLength(120)] string DisplayName,
    [Required, EmailAddress, MaxLength(256)] string Email,
    [Required, MaxLength(256)] string Password,
    [Required] string Role);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LoginRequest(
    [Required, EmailAddress, MaxLength(256)] string Email,
    [Required, MaxLength(256)] string Password);

public sealed record AccountSummary(int Id, string DisplayName, string Role);

public sealed record SessionResponse(
    bool Authenticated,
    string CsrfToken,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AccountSummary? User);
