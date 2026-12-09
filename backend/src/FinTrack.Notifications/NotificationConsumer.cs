using System.Diagnostics;
using System.Text.Json;
using FinTrack.Contracts;
using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Domain;
using FinTrack.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore;

namespace FinTrack.Notifications;

/// <summary>
/// Turns domain events into emails for the tenant's billing contact.
/// Delivery is at-least-once: the email is sent before the inbox row is committed, so a crash in
/// between can produce a duplicate email, but never a lost one. That is the right trade-off for reminders.
/// </summary>
public sealed class NotificationConsumer(
    IServiceScopeFactory scopes, IEmailSender email, RabbitMqConnection rabbit, ILogger<NotificationConsumer> log)
    : RabbitConsumer(rabbit, log)
{
    private const string ConsumerName = "notifications";
    private static readonly ActivitySource Source = new("FinTrack.Notifications");

    protected override string QueueName => "notifications.email";
    protected override IReadOnlyList<string> RoutingKeys =>
        [global::FinTrack.Contracts.RoutingKeys.PaymentReconciled, global::FinTrack.Contracts.RoutingKeys.InvoiceOverdue];
    protected override ActivitySource Tracing => Source;

    protected override Task HandleAsync(string routingKey, ReadOnlyMemory<byte> body, CancellationToken ct) =>
        ProcessAsync(routingKey, body, ct);

    internal async Task ProcessAsync(string routingKey, ReadOnlyMemory<byte> body, CancellationToken ct)
    {
        Guid messageId, tenantId;
        (string Subject, string Text, string Html) mail;
        switch (routingKey)
        {
            case global::FinTrack.Contracts.RoutingKeys.PaymentReconciled:
                var reconciled = Deserialize<PaymentReconciled>(body);
                (messageId, tenantId, mail) = (reconciled.MessageId, reconciled.TenantId, EmailTemplates.PaymentReconciled(reconciled));
                break;
            case global::FinTrack.Contracts.RoutingKeys.InvoiceOverdue:
                var overdue = Deserialize<InvoiceOverdue>(body);
                (messageId, tenantId, mail) = (overdue.MessageId, overdue.TenantId, EmailTemplates.InvoiceOverdue(overdue));
                break;
            default:
                throw new InvalidOperationException($"Unexpected routing key {routingKey}.");
        }

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinTrackDbContext>();

        if (await db.ProcessedMessages.AnyAsync(m => m.MessageId == messageId && m.Consumer == ConsumerName, ct))
            return;

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null || string.IsNullOrWhiteSpace(tenant.BillingEmail))
        {
            log.LogWarning("Tenant {TenantId} has no billing email; skipping notification", tenantId);
        }
        else
        {
            await email.SendAsync(new EmailMessage(tenant.BillingEmail, mail.Subject, mail.Text, mail.Html), ct);
        }

        db.ProcessedMessages.Add(new ProcessedMessage { MessageId = messageId, Consumer = ConsumerName });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Entry point for tests: runs the same logic as a delivered message, without RabbitMQ.</summary>
    internal Task ProcessAsync(string routingKey, ReadOnlyMemory<byte> body, CancellationToken ct = default) =>
        HandleAsync(routingKey, body, ct);

    private static T Deserialize<T>(ReadOnlyMemory<byte> body) =>
        JsonSerializer.Deserialize<T>(body.Span) ?? throw new InvalidOperationException("Empty message body.");
}
