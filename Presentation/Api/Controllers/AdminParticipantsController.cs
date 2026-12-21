using System.ComponentModel.DataAnnotations;
using HarvestBridge.BLL.DTOs.Identity;
using HarvestBridge.BLL.Services.Identity;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HarvestBridge.Controllers;

[ApiController]
[Authorize(Policy = ParticipantRoles.Admin)]
[Route("api/v1/admin/participants")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminParticipantsController(AdminParticipantService participants) : ControllerBase
{
    private CurrentActor Actor => CurrentActor.From(User)
        ?? throw new CommandException(401, "authentication_required", "Sign in to continue.");

    [HttpGet]
    public async Task<ActionResult<ParticipantAccountsPage>> List(
        [FromQuery, Range(1, int.MaxValue)] int? cursor, CancellationToken ct) =>
        Ok(await participants.ListAsync(Actor, cursor ?? 0, ct));

    [HttpPost]
    [ProducesResponseType<ParticipantAccountSummary>(StatusCodes.Status201Created)]
    public async Task<ActionResult<ParticipantAccountSummary>> Create(CreateCoordinatorRequest request, CancellationToken ct)
    {
        var (result, account) = await participants.CreateCoordinatorAsync(Actor, request, ct);
        if (result.Succeeded)
            return StatusCode(StatusCodes.Status201Created, account);

        if (result.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
            throw new CommandException(409, "email_in_use", "An account already uses this email.");

        foreach (var error in result.Errors)
        {
            var field = error.Code switch
            {
                "InvalidEmail" or "InvalidUserName" => "email",
                _ when error.Code.StartsWith("Password", StringComparison.Ordinal) => "password",
                _ => string.Empty
            };
            ModelState.AddModelError(field, error.Description);
        }
        return ValidationProblem(ModelState);
    }

    [HttpPatch("{id:int:min(1)}")]
    public async Task<ActionResult<ParticipantAccountSummary>> SetActive(
        int id, UpdateParticipantStatusRequest request, CancellationToken ct) =>
        Ok(await participants.SetActiveAsync(Actor, id, request.IsActive, ct));
}
