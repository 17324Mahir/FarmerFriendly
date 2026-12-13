using System.Threading.RateLimiting;
using HarvestBridge.BLL;
using HarvestBridge.Commands;
using HarvestBridge.DAL.EF;
using HarvestBridge.DAL.Model;
using HarvestBridge.DAL.Serialization;
using HarvestBridge.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers().AddJsonOptions(options => ApiJson.Configure(options.JsonSerializerOptions));
builder.Services.AddBusinessLogic(builder.Configuration.GetConnectionString("HarvestBridge"));
builder.Services.AddParticipantResourceAuthorization();
builder.Services.AddExceptionHandler<CommandExceptionHandler>();
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = ApiProblems.Enrich);
builder.Services.Configure<ExceptionHandlerOptions>(options => options.StatusCodeSelector = exception =>
    DatabaseFailures.IsUnavailable(exception) ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status500InternalServerError);
builder.Services.AddOpenApi();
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
