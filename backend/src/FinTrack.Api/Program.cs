using System.Text.Json.Serialization;
using FinTrack.Api.Endpoints;
using FinTrack.Api.Security;
using FinTrack.Infrastructure;
using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Domain;
using FinTrack.Infrastructure.Messaging;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

// Secrets (DB connection string, RabbitMQ URI) come from Vault when it is configured.
await builder.Configuration.AddVaultSecretsAsync();

builder.Services.AddFinTrackInfrastructure(builder.Configuration);
builder.Services.AddHostedService<OutboxPublisher>();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// ---- Authentication: Keycloak (OIDC / JWT) ----
var kc = builder.Configuration.GetSection("Keycloak");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        // In Docker the API reaches Keycloak by service name, while browsers use localhost,
        // so metadata is fetched internally and the public issuer is validated explicitly.
        o.MetadataAddress = $"{kc["InternalUrl"]}/realms/{kc["Realm"]}/.well-known/openid-configuration";
        o.RequireHttpsMetadata = builder.Environment.IsProduction();
        o.TokenValidationParameters.ValidIssuer = $"{kc["PublicUrl"]}/realms/{kc["Realm"]}";
        o.TokenValidationParameters.ValidAudience = kc["Audience"];
        o.TokenValidationParameters.RoleClaimType = "roles";
        o.TokenValidationParameters.NameClaimType = "preferred_username";
        o.MapInboundClaims = false;
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.CanRead, p => p.RequireRole(Roles.Admin, Roles.Accountant, Roles.Viewer))
    .AddPolicy(Policies.CanWrite, p => p.RequireRole(Roles.Admin, Roles.Accountant))
    .AddPolicy(Policies.CanApprove, p => p.RequireRole(Roles.Admin));

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:4200"])
    .AllowAnyHeader().AllowAnyMethod()));

builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddDbContextCheck<FinTrackDbContext>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// ---- Observability: OpenTelemetry -> SigNoz (OTLP) ----
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("fintrack-api"))
    .WithTracing(t => t
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddSource("Npgsql")   // Npgsql's built-in ActivitySource
        .AddOtlpExporter())
    .WithMetrics(m => m
        .AddAspNetCoreInstrumentation()
        .AddRuntimeInstrumentation()
        .AddOtlpExporter());

var app = builder.Build();

app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors();
app.UseAuthentication();
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseAuthorization();

app.MapHealthChecks("/health");
app.MapGroup("/api")
    .MapInvoices()
    .MapPayments()
    .MapImports()
    .MapReporting()
    .MapDashboard();

await SeedAsync(app);
app.Run();

// Creates the schema and the demo tenants that match the Keycloak realm import.
// Replace EnsureCreated with EF Core migrations (dotnet ef migrations add Initial) before production.
static async Task SeedAsync(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<FinTrackDbContext>();
    for (var attempt = 1; ; attempt++)
    {
        try { await db.Database.EnsureCreatedAsync(); break; }
        catch when (attempt < 10) { await Task.Delay(2000); }
    }

    if (!await db.Tenants.AnyAsync())
    {
        db.Tenants.AddRange(
            new Tenant { Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), Name = "Maple Dental Group", HomeProvince = Province.ON, BillingEmail = "billing@mapledental.ca" },
            new Tenant { Id = Guid.Parse("22222222-2222-2222-2222-222222222222"), Name = "Coastal Builders Ltd.", HomeProvince = Province.BC, BillingEmail = "accounts@coastalbuilders.ca" });
        await db.SaveChangesAsync();
    }
}

public partial class Program { }
