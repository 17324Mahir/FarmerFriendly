using HarvestBridge.Application.Services;
using HarvestBridge.Infrastructure.EF;
using HarvestBridge.Infrastructure.Exporters;
using HarvestBridge.Presentation.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

// Register the database context with SQL Server.
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddControllers()
    .AddJsonOptions(o =>
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

builder.Services.AddAutoMapper(cfg => { }, typeof(Program));

builder.Services.AddScoped<DemoOrderReader>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<SettlementService>();
builder.Services.AddScoped<ReceiptService>();
builder.Services.AddScoped<DisputeService>();

builder.Services.AddScoped<IAdvanceGate, AdvanceGate>();
builder.Services.AddScoped<CancellationService>();
builder.Services.AddScoped<DemoLogisticsService>();


builder.Services.AddScoped<AcceptanceExportCreator, HtmlExportCreator>();
builder.Services.AddScoped<AcceptanceExportCreator, CsvExportCreator>();

builder.Services.AddAuthentication(DemoHeaderAuthHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, DemoHeaderAuthHandler>(DemoHeaderAuthHandler.SchemeName, null);
builder.Services.AddAuthorization();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();