using System.Text.Json;
using FinTrack.Contracts;
using FinTrack.Infrastructure.Domain;
using FinTrack.Infrastructure.Messaging;
using FinTrack.IntegrationTests.Support;
using FinTrack.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinTrack.IntegrationTests.Workers;

[Collection(WorkerCollection.Name)]
public class NotificationConsumerTests(WorkerFixture fx) : IDisposable
{
    private readonly ServiceProvider _services = fx.Services();
    private readonly RecordingEmailSender _email = new();
    public void Dispose() => _services.Dispose();

    private NotificationConsumer Consumer(IEmailSender? sender = null) => new(
        _services.GetRequiredService<IServiceScopeFactory>(), sender ?? _email,
        _services.GetRequiredService<RabbitMqConnection>(), NullLogger<NotificationConsumer>.Instance);

    private async Task<Guid> TenantAsync(string billingEmail)
    {
        var id = Guid.NewGuid();
        await using var db = fx.Db();
        db.Tenants.Add(new Tenant { Id = id, Name = "Test Co", HomeProvince = Province.ON, BillingEmail = billingEmail });
        await db.SaveChangesAsync();
        return id;
    }

    private static PaymentReconciled Matched(Guid tenant) =>
        new(Guid.NewGuid(), tenant, Guid.NewGuid(), Guid.NewGuid(), "Matched", DateTimeOffset.UtcNow, 565m, "CAD", "INV-1001");

    private static byte[] Body<T>(T evt) => JsonSerializer.SerializeToUtf8Bytes(evt);

    [Fact]
    public async Task Sends_payment_email_to_the_tenants_billing_contact()
    {
        var tenant = await TenantAsync("billing@example.ca");

        await Consumer().ProcessAsync(RoutingKeys.PaymentReconciled, Body(Matched(tenant)));

        var mail = _email.Sent.Should().ContainSingle().Subject;
        mail.To.Should().Be("billing@example.ca");
        mail.Subject.Should().Be("Payment matched to INV-1001");
    }

    [Fact]
    public async Task Sends_overdue_reminders()
    {
        var tenant = await TenantAsync("ap@example.ca");
        var evt = new InvoiceOverdue(Guid.NewGuid(), tenant, Guid.NewGuid(), "INV-9", "Vendor", 10m, "CAD",
            new DateOnly(2026, 10, 1), 4, DateTimeOffset.UtcNow);

        await Consumer().ProcessAsync(RoutingKeys.InvoiceOverdue, Body(evt));

        _email.Sent.Should().ContainSingle().Which.Subject.Should().Be("Invoice INV-9 is 4 days overdue");
    }

    [Fact]
    public async Task Duplicate_messages_send_one_email()
    {
        var tenant = await TenantAsync("dup@example.ca");
        var evt = Matched(tenant);

        await Consumer().ProcessAsync(RoutingKeys.PaymentReconciled, Body(evt));
        await Consumer().ProcessAsync(RoutingKeys.PaymentReconciled, Body(evt));

        _email.Sent.Should().ContainSingle();
    }

    [Fact]
    public async Task Tenants_without_billing_email_are_skipped_but_marked_processed()
    {
        var tenant = await TenantAsync("");
        var evt = Matched(tenant);

        await Consumer().ProcessAsync(RoutingKeys.PaymentReconciled, Body(evt));

        _email.Sent.Should().BeEmpty();
        await using var db = fx.Db();
        (await db.ProcessedMessages.AnyAsync(m => m.MessageId == evt.MessageId && m.Consumer == "notifications")).Should().BeTrue();
    }

    [Fact]
    public async Task Smtp_failure_leaves_the_message_unprocessed_so_it_is_retried()
    {
        var tenant = await TenantAsync("down@example.ca");
        var evt = Matched(tenant);

        var act = () => Consumer(new FailingEmailSender()).ProcessAsync(RoutingKeys.PaymentReconciled, Body(evt));

        await act.Should().ThrowAsync<IOException>();
        await using var db = fx.Db();
        (await db.ProcessedMessages.AnyAsync(m => m.MessageId == evt.MessageId)).Should().BeFalse();
    }

    [Fact]
    public async Task Unknown_routing_keys_are_rejected()
    {
        var act = () => Consumer().ProcessAsync("something.else", Body(new { }));
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    private sealed class RecordingEmailSender : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public Task SendAsync(EmailMessage message, CancellationToken ct) { lock (Sent) Sent.Add(message); return Task.CompletedTask; }
    }

    private sealed class FailingEmailSender : IEmailSender
    {
        public Task SendAsync(EmailMessage message, CancellationToken ct) => throw new IOException("SMTP unavailable");
    }
}
