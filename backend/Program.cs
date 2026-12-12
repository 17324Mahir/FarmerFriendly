using System.Threading.RateLimiting;
using HarvestBridge.Api.Modules.Sales;
using HarvestBridge.Api.Modules.Sales.Orders;
using HarvestBridge.Api.Modules.Settlement;
using HarvestBridge.Api.Platform.Http;
using HarvestBridge.Api.Platform.Identity;
using HarvestBridge.Api.Platform.Identity.Provisioning;
using HarvestBridge.Api.Platform.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers().AddJsonOptions(options => ApiJson.Configure(options.JsonSerializerOptions));
builder.Services.AddScoped<SalesScope>();
builder.Services.AddScoped<ICommandRunner, CommandRunner>();
builder.Services.AddSalesHandoffs();
builder.Services.AddSettlement();
builder.Services.AddParticipantResourceAuthorization();
builder.Services.AddExceptionHandler<CommandExceptionHandler>();
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = ApiProblems.Enrich);
builder.Services.Configure<ExceptionHandlerOptions>(options => options.StatusCodeSelector = exception =>
{
    for (Exception? cause = exception; cause is not null; cause = cause.InnerException)
    {
        if (cause is DatabaseNotConfiguredException ||
            cause is SqlException sql && (sql.IsTransient || sql.Number is -2 or 4060 or 40613 or 40615))
            return StatusCodes.Status503ServiceUnavailable;
    }
    return StatusCodes.Status500InternalServerError;
});
builder.Services.AddOpenApi();
builder.Services.AddDbContext<HarvestBridgeDbContext>(options =>
{
    var connection = builder.Configuration.GetConnectionString("HarvestBridge");
    options.UseSqlServer(connection);
    if (string.IsNullOrWhiteSpace(connection))
        options.AddInterceptors(new MissingDatabaseConnection());
});
builder.Services.AddHealthChecks().AddDbContextCheck<HarvestBridgeDbContext>(
    name: "database_schema", customTestQuery: DatabaseReadiness.CheckAsync);
builder.Services.AddIdentity<ApplicationUser, IdentityRole<int>>(options =>
{
    options.Stores.SchemaVersion = IdentitySchemaVersions.Version2;
    options.User.RequireUniqueEmail = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
})
    .AddEntityFrameworkStores<HarvestBridgeDbContext>()
    .AddClaimsPrincipalFactory<ActorClaimsFactory>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<SessionCookieEvents>();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "__Host-HarvestBridge.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.EventsType = typeof(SessionCookieEvents);
});
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "__Host-HarvestBridge.Csrf";
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.SuppressReadingTokenFromFormBody = true;
});
var protection = builder.Services.AddDataProtection().SetApplicationName("HarvestBridge");
if (builder.Configuration["DataProtection:KeyRingDirectory"] is { Length: > 0 } keyDirectory)
{
    var certificate = builder.Configuration["DataProtection:CertificateThumbprint"];
    if (string.IsNullOrWhiteSpace(certificate))
        throw new InvalidOperationException("A shared key ring requires its encryption certificate thumbprint.");
    protection.PersistKeysToFileSystem(new DirectoryInfo(keyDirectory)).ProtectKeysWithCertificate(certificate);
}
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
    foreach (var role in ParticipantRoles.All)
        options.AddPolicy(role, policy => policy.RequireAuthenticatedUser().RequireRole(role));
});
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
    options.OnRejected = (context, _) => new ValueTask(ApiProblems.WriteAsync(
        context.HttpContext, 429, "rate_limited", "Too many login attempts. Try again later."));
});

var app = builder.Build();
if (args.FirstOrDefault() == "provision-participant")
{
    Environment.ExitCode = await ParticipantProvisioningCommand.RunAsync(app.Services, args[1..]);
    return;
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.Use(ApiProblems.ValidateCsrfAsync);
if (app.Environment.IsDevelopment())
    app.MapOpenApi().AllowAnonymous();
app.MapControllers();
app.MapHealthChecks("/api/v1/health/live", new HealthCheckOptions
{
    Predicate = _ => false
}).AllowAnonymous();
app.MapHealthChecks("/api/v1/health/ready").AllowAnonymous();

app.Run();

public partial class Program { }
