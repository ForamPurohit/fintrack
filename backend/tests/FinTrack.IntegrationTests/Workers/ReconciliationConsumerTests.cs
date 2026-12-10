using System.Text.Json;
using FinTrack.Contracts;
using FinTrack.Infrastructure.Domain;
using FinTrack.Infrastructure.Messaging;
using FinTrack.IntegrationTests.Support;
using FinTrack.Reconciliation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinTrack.IntegrationTests.Workers;

[Collection(WorkerCollection.Name)]
public class ReconciliationConsumerTests(WorkerFixture fx) : IDisposable
{
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly ServiceProvider _services = fx.Services();

    private PaymentRecordedConsumer Consumer => new(
        _services.GetRequiredService<IServiceScopeFactory>(),
        _services.GetRequiredService<RabbitMqConnection>(),
        NullLogger<PaymentRecordedConsumer>.Instance);

    public void Dispose() => _services.Dispose();

    private async Task<PaymentRecorded> SeedAsync(decimal paymentAmount, string? reference, params Invoice[] invoices)
    {
        await using var db = fx.Db(_tenant);
        db.Invoices.AddRange(invoices);
        var payment = Db.Payment(paymentAmount, reference);
        db.Payments.Add(payment);
        await db.SaveChangesAsync();
        return new PaymentRecorded(Guid.NewGuid(), _tenant, payment.Id, paymentAmount, "CAD", reference, DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Matches_payment_marks_invoice_paid_and_emits_reconciled_event()
    {
        var invoice = Db.Invoice("R-1001", 565m);
        var evt = await SeedAsync(565m, "EFT R-1001", invoice);

        await Consumer.ReconcileAsync(evt, default);

        await using var db = fx.Db(_tenant);
        var payment = await db.Payments.SingleAsync(p => p.Id == evt.PaymentId);
        payment.Status.Should().Be(PaymentStatus.Matched);
        payment.MatchedInvoiceId.Should().Be(invoice.Id);
        (await db.Invoices.SingleAsync(i => i.Id == invoice.Id)).Status.Should().Be(InvoiceStatus.Paid);

        var outbox = await db.Outbox.Where(o => o.RoutingKey == RoutingKeys.PaymentReconciled).ToListAsync();
        // Compare parsed values, not text: PostgreSQL jsonb normalises whitespace in stored JSON.
        var reconciled = JsonSerializer.Deserialize<PaymentReconciled>(
            outbox.Single(o => o.Payload.Contains(evt.PaymentId.ToString())).Payload)!;
        reconciled.Outcome.Should().Be("Matched");
        reconciled.InvoiceNumber.Should().Be("R-1001");
        reconciled.InvoiceId.Should().Be(invoice.Id);
        (await db.AuditEntries.AnyAsync(a => a.Actor == "system:reconciliation" && a.Action == "payment.matched")).Should().BeTrue();
    }

    [Fact]
    public async Task Ambiguous_payment_goes_to_review_with_a_reason()
    {
        var evt = await SeedAsync(100m, null, Db.Invoice("R-A", 100m), Db.Invoice("R-B", 100m));

        await Consumer.ReconcileAsync(evt, default);

        await using var db = fx.Db(_tenant);
        var payment = await db.Payments.SingleAsync(p => p.Id == evt.PaymentId);
        payment.Status.Should().Be(PaymentStatus.NeedsReview);
        payment.ReviewReason.Should().Be("2 open invoices share this amount.");
        (await db.Invoices.CountAsync(i => i.Status == InvoiceStatus.Paid)).Should().Be(0);
    }

    [Fact]
    public async Task Paid_and_void_invoices_are_never_matched()
    {
        var evt = await SeedAsync(50m, null, Db.Invoice("R-PAID", 50m, InvoiceStatus.Paid), Db.Invoice("R-VOID", 50m, InvoiceStatus.Void));

        await Consumer.ReconcileAsync(evt, default);

        await using var db = fx.Db(_tenant);
        (await db.Payments.SingleAsync(p => p.Id == evt.PaymentId)).Status.Should().Be(PaymentStatus.NeedsReview);
    }

    [Fact]
    public async Task Only_invoices_of_the_payments_tenant_are_considered()
    {
        await using (var other = fx.Db(Guid.NewGuid()))
        {
            other.Invoices.Add(Db.Invoice("R-OTHER", 77m));
            await other.SaveChangesAsync();
        }
        var evt = await SeedAsync(77m, "R-OTHER");

        await Consumer.ReconcileAsync(evt, default);

        await using var db = fx.Db(_tenant);
        (await db.Payments.SingleAsync(p => p.Id == evt.PaymentId)).Status.Should().Be(PaymentStatus.NeedsReview);
    }

    [Fact]
    public async Task Redelivered_messages_are_applied_only_once()
    {
        var evt = await SeedAsync(10m, null, Db.Invoice("R-ONCE", 10m));

        await Consumer.ReconcileAsync(evt, default);
        await Consumer.ReconcileAsync(evt, default);

        await using var db = fx.Db(_tenant);
        (await db.ProcessedMessages.CountAsync(m => m.MessageId == evt.MessageId)).Should().Be(1);
        var events = await db.Outbox.Where(o => o.RoutingKey == RoutingKeys.PaymentReconciled).ToListAsync();
        events.Count(o => o.Payload.Contains(evt.PaymentId.ToString())).Should().Be(1);
    }

    [Fact]
    public async Task Missing_payment_throws_so_the_message_is_dead_lettered()
    {
        var evt = new PaymentRecorded(Guid.NewGuid(), _tenant, Guid.NewGuid(), 1m, "CAD", null, DateTimeOffset.UtcNow);

        var act = () => Consumer.ReconcileAsync(evt, default);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not found*");
    }
}
