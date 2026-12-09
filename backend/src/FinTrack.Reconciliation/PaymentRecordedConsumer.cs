using System.Diagnostics;
using System.Text.Json;
using FinTrack.Contracts;
using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Domain;
using FinTrack.Infrastructure.Matching;
using FinTrack.Infrastructure.Messaging;
using FinTrack.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace FinTrack.Reconciliation;

/// <summary>
/// Consumes payment.recorded events and tries to match each payment to an open invoice.
/// Idempotent: the message id is recorded in processed_messages in the same transaction
/// as the match, so a redelivered message is acknowledged without being applied twice.
/// </summary>
public sealed class PaymentRecordedConsumer(
    IServiceScopeFactory scopes, RabbitMqConnection rabbit, ILogger<PaymentRecordedConsumer> log)
    : RabbitConsumer(rabbit, log)
{
    private const string ConsumerName = "reconciliation";
    private static readonly ActivitySource Source = new("FinTrack.Reconciliation");

    protected override string QueueName => "reconciliation.payment-recorded";
    protected override IReadOnlyList<string> RoutingKeys => [global::FinTrack.Contracts.RoutingKeys.PaymentRecorded];
    protected override ActivitySource Tracing => Source;

    protected override Task HandleAsync(string routingKey, ReadOnlyMemory<byte> body, CancellationToken ct)
    {
        var evt = JsonSerializer.Deserialize<PaymentRecorded>(body.Span)
                  ?? throw new InvalidOperationException("Empty message body.");
        Activity.Current?.SetTag("fintrack.tenant_id", evt.TenantId);
        return ReconcileAsync(evt, ct);
    }

    internal async Task ReconcileAsync(PaymentRecorded evt, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(evt.TenantId);
        var db = scope.ServiceProvider.GetRequiredService<FinTrackDbContext>();

        if (await db.ProcessedMessages.AnyAsync(m => m.MessageId == evt.MessageId && m.Consumer == ConsumerName, ct))
        {
            log.LogInformation("Message {MessageId} already processed; skipping", evt.MessageId);
            return;
        }

        var payment = await db.Payments.FirstOrDefaultAsync(p => p.Id == evt.PaymentId, ct)
                      ?? throw new InvalidOperationException($"Payment {evt.PaymentId} not found.");

        var openInvoices = await db.Invoices
            .Where(i => i.Status == InvoiceStatus.Approved || i.Status == InvoiceStatus.Draft)
            .ToListAsync(ct);

        var result = PaymentMatcher.Match(payment, openInvoices);
        if (result.Outcome == MatchOutcome.Matched && result.Invoice is { } invoice)
        {
            payment.Status = PaymentStatus.Matched;
            payment.MatchedInvoiceId = invoice.Id;
            invoice.Status = InvoiceStatus.Paid;
            invoice.PaidByPaymentId = payment.Id;
        }
        else
        {
            payment.Status = PaymentStatus.NeedsReview;
            payment.ReviewReason = result.Reason;
        }

        db.Audit("system:reconciliation", $"payment.{result.Outcome.ToString().ToLowerInvariant()}", nameof(Payment), payment.Id);
        db.ProcessedMessages.Add(new ProcessedMessage { MessageId = evt.MessageId, Consumer = ConsumerName });

        var outId = Guid.NewGuid();
        db.Enqueue(global::FinTrack.Contracts.RoutingKeys.PaymentReconciled, outId, new PaymentReconciled(
            outId, evt.TenantId, payment.Id, payment.MatchedInvoiceId, result.Outcome.ToString(), DateTimeOffset.UtcNow,
            payment.Amount, payment.Currency, result.Invoice?.InvoiceNumber, result.Reason));

        // One SaveChanges = one transaction: match + inbox row + outbox row commit together.
        await db.SaveChangesAsync(ct);
        log.LogInformation("Payment {PaymentId}: {Outcome} {Reason}", payment.Id, result.Outcome, result.Reason);
    }
}
