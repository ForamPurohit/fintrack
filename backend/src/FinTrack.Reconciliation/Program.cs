using FinTrack.Infrastructure;
using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Messaging;
using FinTrack.Reconciliation;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = Host.CreateApplicationBuilder(args);

await builder.Configuration.AddVaultSecretsAsync();

builder.Services.AddFinTrackInfrastructure(builder.Configuration);
builder.Services.AddHostedService<PaymentRecordedConsumer>();
builder.Services.AddHostedService<OverdueInvoiceScanner>();
builder.Services.AddHostedService<OutboxPublisher>();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("fintrack-reconciliation"))
    .WithTracing(t => t
        .AddSource("FinTrack.Reconciliation")
        .AddSource("Npgsql")   // Npgsql's built-in ActivitySource
        .AddOtlpExporter());

builder.Build().Run();
