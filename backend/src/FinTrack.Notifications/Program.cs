using FinTrack.Infrastructure;
using FinTrack.Infrastructure.Data;
using FinTrack.Notifications;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = Host.CreateApplicationBuilder(args);

await builder.Configuration.AddVaultSecretsAsync();

builder.Services.AddFinTrackInfrastructure(builder.Configuration);
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddHostedService<NotificationConsumer>();

builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("fintrack-notifications"))
    .WithTracing(t => t
        .AddSource("FinTrack.Notifications")
        .AddSource("Npgsql")   // Npgsql's built-in ActivitySource
        .AddOtlpExporter());

builder.Build().Run();
