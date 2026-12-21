using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HarvestBridge.BLL.Services.Identity.Provisioning;
using HarvestBridge.DAL.EF;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HarvestBridge.IntegrationTests;

public sealed class AccountTests : IAsyncLifetime
{
    private const string Email = "participant@example.test";
    private const string Password = "Test-account-43!";
    private const string DisplayName = "Pilot participant";
    private readonly AccountApi api = new();

    public async Task InitializeAsync()
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>().Database.EnsureCreatedAsync();
    }

    public Task DisposeAsync() => api.DisposeAsync().AsTask();

    [Theory]
    [InlineData("Farmer")]
    [InlineData("Buyer")]
    public async Task Public_participant_can_register_sign_in_and_sign_out(string role)
    {
        using var browser = api.CreateBrowser();
        var anonymous = await Session(browser);
        Assert.False(anonymous.Authenticated);
        Assert.Null(anonymous.User);

        using var created = await Post(browser, "register", Registration(role), anonymous.CsrfToken);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var loggedIn = await SignIn(browser);
        Assert.True(loggedIn.Authenticated);
        Assert.NotNull(loggedIn.User);
        Assert.True(loggedIn.User.Id > 0);
        Assert.Equal(DisplayName, loggedIn.User.DisplayName);
        Assert.Equal(role, loggedIn.User.Role);

        using var stale = await Post(browser, "logout", null, anonymous.CsrfToken);
        await AssertProblem(stale, HttpStatusCode.BadRequest, "invalid_csrf_token");
        using var logout = await Post(browser, "logout", null, loggedIn.CsrfToken);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.False((await Session(browser)).Authenticated);
    }

    [Theory]
    [InlineData("Coordinator")]
    [InlineData("TransportOperator")]
    [InlineData("StorageOperator")]
    [InlineData("Driver")]
    [InlineData("Admin")]
    public async Task Staff_roles_cannot_self_register(string role)
    {
        using var browser = api.CreateBrowser();
        using var response = await Post(browser, "register", Registration(role), (await Session(browser)).CsrfToken);
        await AssertProblem(response, HttpStatusCode.BadRequest);
        await using var scope = api.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>().Users.AnyAsync());
    }

    [Fact]
    public async Task Normalized_email_can_only_register_once()
    {
        using var browser = api.CreateBrowser();
        var token = (await Session(browser)).CsrfToken;
        using var first = await Post(browser, "register", Registration("Buyer"), token);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        using var duplicate = await Post(browser, "register", Registration("Farmer", Email.ToUpperInvariant()), token);
        await AssertProblem(duplicate, HttpStatusCode.Conflict, "email_in_use");

        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();
        Assert.Single(await db.Users.ToListAsync());
        Assert.Single(await db.UserRoles.ToListAsync());
        Assert.Equal("Buyer", (await SignIn(browser)).User!.Role);
    }

    [Fact]
    public async Task Unknown_email_and_wrong_password_return_the_same_error()
    {
        using var browser = api.CreateBrowser();
        var token = (await Session(browser)).CsrfToken;
        using var created = await Post(browser, "register", Registration("Buyer"), token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var wrong = await Post(browser, "login", new { email = Email, password = "incorrect" }, token);
        using var missing = await Post(browser, "login", new { email = "unknown@example.test", password = Password }, token);
        var first = await AssertProblem(wrong, HttpStatusCode.Unauthorized, "invalid_credentials");
        var second = await AssertProblem(missing, HttpStatusCode.Unauthorized, "invalid_credentials");
        Assert.Equal(first.GetProperty("title").GetString(), second.GetProperty("title").GetString());
        Assert.False((await Session(browser)).Authenticated);
    }

    [Fact]
    public async Task Repeated_failed_logins_temporarily_lock_the_account()
    {
        using var browser = api.CreateBrowser();
        var token = (await Session(browser)).CsrfToken;
        using var created = await Post(browser, "register", Registration("Buyer"), token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var rejected = await Post(browser, "login", new { email = Email, password = "incorrect" }, token);
            await AssertProblem(rejected, HttpStatusCode.Unauthorized, "invalid_credentials");
        }
        using var locked = await Post(browser, "login", new { email = Email, password = Password }, token);
        await AssertProblem(locked, HttpStatusCode.Unauthorized, "invalid_credentials");
        Assert.False((await Session(browser)).Authenticated);
        await using var scope = api.Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>().Users.SingleAsync();
        Assert.True(user.LockoutEnd > DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task All_account_mutations_require_a_csrf_header()
    {
        using var browser = api.CreateBrowser();
        var token = (await Session(browser)).CsrfToken;
        using var deniedRegistration = await Post(browser, "register", Registration("Buyer"), null);
        await AssertProblem(deniedRegistration, HttpStatusCode.BadRequest, "invalid_csrf_token");
        using var created = await Post(browser, "register", Registration("Buyer"), token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var deniedLogin = await Post(browser, "login", new { email = Email, password = Password }, null);
        await AssertProblem(deniedLogin, HttpStatusCode.BadRequest, "invalid_csrf_token");
        await SignIn(browser);
        using var deniedLogout = await Post(browser, "logout", null, null);
        await AssertProblem(deniedLogout, HttpStatusCode.BadRequest, "invalid_csrf_token");
        Assert.True((await Session(browser)).Authenticated);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Session_ends_on_next_request_after_deactivation_or_role_removal(bool deactivate)
    {
        using var browser = api.CreateBrowser();
        using var created = await Post(browser, "register", Registration("Buyer"), (await Session(browser)).CsrfToken);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var signedIn = await SignIn(browser);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();
            if (deactivate)
                (await db.Users.SingleAsync()).IsActive = false;
            else
                db.UserRoles.Remove(await db.UserRoles.SingleAsync());
            await db.SaveChangesAsync();
        }

        using var denied = await Post(browser, "logout", null, signedIn.CsrfToken);
        await AssertProblem(denied, HttpStatusCode.Unauthorized, "authentication_required");
        Assert.False((await Session(browser)).Authenticated);
    }

    [Fact]
    public async Task Admin_can_create_a_coordinator_and_revoke_sessions_by_deactivating_the_account()
    {
        const string participants = "/api/v1/admin/participants";
        const string adminEmail = "administrator@example.test";
        const string coordinatorEmail = "coordinator@example.test";
        int adminId;
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HarvestBridgeDbContext>();
            var connection = (SqliteConnection)db.Database.GetDbConnection();
            connection.CreateFunction("IS_ROLEMEMBER", (string role) => role == "HarvestBridgeProvisioner" ? 1 : 0);
            var provisioner = scope.ServiceProvider.GetRequiredService<ParticipantProvisioner>();
            adminId = await provisioner.CreateAsync(new("Admin", adminEmail, "Demo Admin", null), Password);
        }

        using var admin = api.CreateBrowser();
        using var coordinator = api.CreateBrowser();
        using var freshBrowser = api.CreateBrowser();
        using var anonymous = await coordinator.GetAsync(participants);
        await AssertProblem(anonymous, HttpStatusCode.Unauthorized, "authentication_required");

        var adminSession = await SignIn(admin, adminEmail);
        Assert.Equal("Admin", adminSession.User!.Role);
        var registration = new { displayName = "Demo Coordinator", email = coordinatorEmail, password = Password };
        using var csrfDenied = await admin.PostAsJsonAsync(participants, registration);
        await AssertProblem(csrfDenied, HttpStatusCode.BadRequest, "invalid_csrf_token");

        admin.DefaultRequestHeaders.Add("X-CSRF-TOKEN", adminSession.CsrfToken);
        using var created = await admin.PostAsJsonAsync(participants, registration);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var account = await created.Content.ReadFromJsonAsync<ParticipantData>();
        Assert.NotNull(account);
        Assert.Equal("Coordinator", account.Role);
        Assert.Equal(coordinatorEmail, account.Email);
        Assert.True(account.IsActive);

        using var duplicate = await admin.PostAsJsonAsync(participants, registration);
        await AssertProblem(duplicate, HttpStatusCode.Conflict, "email_in_use");
        var page = await admin.GetFromJsonAsync<ParticipantPage>(participants);
        Assert.NotNull(page);
        Assert.Equal(account, Assert.Single(page.Items));
        Assert.Null(page.NextCursor);
        var nextPage = await admin.GetFromJsonAsync<ParticipantPage>($"{participants}?cursor={account.Id}");
        Assert.NotNull(nextPage);
        Assert.Empty(nextPage.Items);
        using var lockedAdmin = await admin.PatchAsJsonAsync($"{participants}/{adminId}", new { isActive = false });
        Assert.Equal(HttpStatusCode.NotFound, lockedAdmin.StatusCode);

        Assert.True((await SignIn(coordinator, coordinatorEmail)).Authenticated);
        using var forbidden = await coordinator.GetAsync(participants);
        await AssertProblem(forbidden, HttpStatusCode.Forbidden, "forbidden");
        var target = $"{participants}/{account.Id}";
        using var missingStatus = await admin.PatchAsJsonAsync(target, new { });
        Assert.Equal(HttpStatusCode.BadRequest, missingStatus.StatusCode);

        using var deactivated = await admin.PatchAsJsonAsync(target, new { isActive = false });
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        Assert.False((await deactivated.Content.ReadFromJsonAsync<ParticipantData>())!.IsActive);
        using var denied = await Post(freshBrowser, "login", new { email = coordinatorEmail, password = Password },
            (await Session(freshBrowser)).CsrfToken);
        await AssertProblem(denied, HttpStatusCode.Unauthorized, "invalid_credentials");

        using var reactivated = await admin.PatchAsJsonAsync(target, new { isActive = true });
        Assert.Equal(HttpStatusCode.OK, reactivated.StatusCode);
        Assert.False((await Session(coordinator)).Authenticated);
        Assert.True((await SignIn(freshBrowser, coordinatorEmail)).Authenticated);
    }

    private static object Registration(string role, string email = Email) =>
        new { displayName = DisplayName, email, password = Password, role };

    private static async Task<SessionData> SignIn(HttpClient browser, string email = Email)
    {
        var token = (await Session(browser)).CsrfToken;
        using var login = await Post(browser, "login", new { email, password = Password }, token);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains(login.Headers.GetValues("Set-Cookie"), cookie =>
            cookie.StartsWith("__Host-HarvestBridge.Session=", StringComparison.Ordinal) &&
            cookie.Contains("; secure", StringComparison.OrdinalIgnoreCase) &&
            cookie.Contains("; httponly", StringComparison.OrdinalIgnoreCase));
        return await Session(browser);
    }

    private static async Task<SessionData> Session(HttpClient browser)
    {
        using var response = await browser.GetAsync("/api/v1/auth/session");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var session = await response.Content.ReadFromJsonAsync<SessionData>();
        Assert.NotNull(session);
        Assert.False(string.IsNullOrWhiteSpace(session.CsrfToken));
        return session;
    }

    private static async Task<HttpResponseMessage> Post(HttpClient browser, string action, object? body, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/auth/{action}");
        if (body is not null)
            request.Content = JsonContent.Create(body);
        if (token is not null)
            request.Headers.Add("X-CSRF-TOKEN", token);
        return await browser.SendAsync(request);
    }

    private static async Task<JsonElement> AssertProblem(HttpResponseMessage response, HttpStatusCode status, string? code = null)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
        foreach (var field in new[] { "type", "title", "code", "traceId" })
            Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty(field).GetString()));
        if (code is not null)
            Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    private sealed record SessionData(bool Authenticated, string CsrfToken, UserData? User);
    private sealed record UserData(int Id, string DisplayName, string Role);
    private sealed record ParticipantData(int Id, string DisplayName, string Email, string Role, bool IsActive);
    private sealed record ParticipantPage(ParticipantData[] Items, string? NextCursor);
}
