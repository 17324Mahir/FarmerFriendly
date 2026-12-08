using System.Security.Claims;
using System.Text.Encodings.Web;
using HarvestBridge.Infrastructure.EF;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HarvestBridge.Presentation.Authorization
{
    // Row shape of demo.Users
    public class DemoUser
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Role { get; set; } = "";
    }

    // Demo login: reads X-User-Id and signs the request in as that demo user.
    // Replace with the real Identity cookie scheme when the platform module is ready.
    public class DemoHeaderAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public const string SchemeName = "DemoHeader";

        private readonly AppDbContext _db;

        public DemoHeaderAuthHandler(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder,
            AppDbContext db) : base(options, logger, encoder)
        {
            _db = db;
        }

        protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-User-Id", out var raw))
                return AuthenticateResult.NoResult();          // Not logged in

            if (!int.TryParse(raw, out var userId))
                return AuthenticateResult.Fail("Invalid X-User-Id.");

            var user = await _db.Database.SqlQuery<DemoUser>(
                    $"SELECT Id, Name, Role FROM demo.Users WHERE Id = {userId}")
                .FirstOrDefaultAsync();

            if (user == null)
                return AuthenticateResult.Fail("Unknown user.");

            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.Name),
                new Claim(ClaimTypes.Role, user.Role)
            };

            var identity = new ClaimsIdentity(claims, SchemeName);
            return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
        }

        // 401 as problem+json
        protected override Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = 401;
            return Response.WriteAsJsonAsync(
                new { status = 401, title = "unauthenticated", detail = "Send a valid X-User-Id header." },
                options: null, contentType: "application/problem+json");
        }

        // 403 as problem+json (wrong role)
        protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = 403;
            return Response.WriteAsJsonAsync(
                new { status = 403, title = "forbidden", detail = "Your role cannot do this action." },
                options: null, contentType: "application/problem+json");
        }
    }
}