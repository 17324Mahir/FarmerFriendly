using HarvestBridge.BLL.DTOs.Identity;
using HarvestBridge.BLL.Services.Identity;
using HarvestBridge.DAL.Model;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HarvestBridge.Controllers;

[ApiController]
[Route("api/v1/auth")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AccountsController(AccountService accounts, IAntiforgery antiforgery) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("session")]
    public ActionResult<SessionResponse> Session()
    {
        var actor = CurrentActor.From(User);
        var account = actor is null ? null : new AccountSummary(actor.UserId, actor.DisplayName, actor.Role);
        var token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken!;
        return new SessionResponse(account is not null, token, account);
    }

    [AllowAnonymous]
    [HttpPost("register")]
    [ProducesResponseType<AccountSummary>(StatusCodes.Status201Created)]
    public async Task<ActionResult<AccountSummary>> Register(RegisterAccountRequest request, CancellationToken cancellationToken)
    {
        var (result, account) = await accounts.RegisterAsync(request, cancellationToken);
        if (result.Succeeded)
            return StatusCode(StatusCodes.Status201Created, account);

        if (result.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
            return AccountProblem(StatusCodes.Status409Conflict, "email_in_use", "An account already uses this email.");

        foreach (var error in result.Errors)
        {
            var field = error.Code switch
            {
                "InvalidRole" => "role",
                "InvalidEmail" or "InvalidUserName" => "email",
                _ when error.Code.StartsWith("Password", StringComparison.Ordinal) => "password",
                _ => string.Empty
            };
            ModelState.AddModelError(field, error.Description);
        }
        return ValidationProblem(ModelState);
    }

    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [HttpPost("login")]
    public async Task<ActionResult<AccountSummary>> Login(LoginRequest request)
    {
        var account = await accounts.LoginAsync(request);
        if (account is null)
            return AccountProblem(StatusCodes.Status401Unauthorized, "invalid_credentials", "Invalid email or password.");
        return Ok(account);
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await accounts.LogoutAsync();
        return NoContent();
    }

    private ObjectResult AccountProblem(int status, string code, string title)
    {
        var result = Problem(statusCode: status, title: title);
        var details = (ProblemDetails)result.Value!;
        details.Extensions["code"] = code;
        return result;
    }
}
