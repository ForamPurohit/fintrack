using System.Text;
using FinTrack.Contracts;
using FinTrack.Infrastructure.Domain;
using FinTrack.Infrastructure.Messaging;
using FinTrack.IntegrationTests.Support;
using FinTrack.Reconciliation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;

namespace FinTrack.IntegrationTests.Workers;

/// <summary>End-to-end messaging against a real RabbitMQ broker: outbox -> exchange -> consumer -> database.</summary>
[Collection(WorkerCollection.Name)]
public class MessagingPipelineTests(WorkerFixture fx)
{
    [Fact]
    public async Task Outbox_publisher_sends_pending_messages_and_marks_them_published()
    {
        await using var services = fx.Services();
        var rabbit = services.GetRequiredService<RabbitMqConnection>();
        using var channel = rabbit.CreateChannel();
        channel.ConfirmSelect();

        var routingKey = $"test.{Guid.NewGuid():N}";
        var queue = channel.QueueDeclare().QueueName;          // exclusive, auto-delete
        channel.QueueBind(queue, RoutingKeys.Exchange, routingKey);

        var id = Guid.NewGuid();
        await using (var db = fx.Db())
        {
            db.Enqueue(routingKey, id, new { Value = 42 });
            await db.SaveChangesAsync();
        }

        var publisher = ActivatorUtilities.CreateInstance<OutboxPublisher>(services);
        (await publisher.PublishBatchAsync(channel, default)).Should().BeGreaterThan(0);

        var delivered = channel.BasicGet(queue, autoAck: true);
        delivered.Should().NotBeNull();
        delivered!.BasicProperties.MessageId.Should().Be(id.ToString());
        delivered.BasicProperties.Persistent.Should().BeTrue();
        Encoding.UTF8.GetString(delivered.Body.Span).Should().Contain("42");

        await using var check = fx.Db();
        var row = await check.Outbox.SingleAsync(o => o.Id == id);
        row.PublishedAt.Should().NotBeNull();
        row.Attempts.Should().Be(1);

        (await publisher.PublishBatchAsync(channel, default)).Should().Be(0, "nothing is left to publish");
    }

    [Fact]
    public async Task Recorded_payment_flows_through_rabbitmq_and_gets_matched()
    {
        var tenant = Guid.NewGuid();
        Payment payment;
        await using (var db = fx.Db(tenant))
        {
            db.Invoices.Add(Db.Invoice("E2E-1", 321m));
            payment = Db.Payment(321m, "EFT E2E-1");
            db.Payments.Add(payment);
            var msgId = Guid.NewGuid();
            db.Enqueue(RoutingKeys.PaymentRecorded, msgId,
                new PaymentRecorded(msgId, tenant, payment.Id, 321m, "CAD", "EFT E2E-1", DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }

        await using var workers = await StartWorkersAsync();

        await Eventually.Assert(async () =>
        {
            await using var db = fx.Db(tenant);
            return (await db.Payments.SingleAsync(p => p.Id == payment.Id)).Status == PaymentStatus.Matched;
        }, "the payment is matched by the reconciliation service");

        await Eventually.Assert(async () =>
        {
            await using var db = fx.Db();
            var events = await db.Outbox.Where(o => o.RoutingKey == RoutingKeys.PaymentReconciled && o.PublishedAt != null).ToListAsync();
            return events.Any(e => e.Payload.Contains(payment.Id.ToString()));
        }, "the payment.reconciled event is published");
    }

    [Fact]
    public async Task Poison_messages_land_in_the_dead_letter_queue()
    {
        await using var workers = await StartWorkersAsync();
        await using var services = fx.Services();
        using var channel = services.GetRequiredService<RabbitMqConnection>().CreateChannel();
        channel.QueuePurge("reconciliation.payment-recorded.dlq");

        var props = channel.CreateBasicProperties();
        props.MessageId = Guid.NewGuid().ToString();
        channel.BasicPublish(RoutingKeys.Exchange, RoutingKeys.PaymentRecorded, props, "this is not json"u8.ToArray());

        BasicGetResult? dead = null;
        await Eventually.Assert(() =>
        {
            dead = channel.BasicGet("reconciliation.payment-recorded.dlq", autoAck: true);
            return Task.FromResult(dead is not null);
        }, "the bad message is dead-lettered");

        dead!.BasicProperties.MessageId.Should().Be(props.MessageId);
    }

    /// <summary>Runs the reconciliation host's background services (consumer, outbox publisher) in-process.</summary>
    private async Task<WorkerHost> StartWorkersAsync()
    {
        var services = fx.Services(s =>
        {
            s.AddHostedService<PaymentRecordedConsumer>();
            s.AddHostedService<OutboxPublisher>();
        });
        var hosted = services.GetServices<IHostedService>().ToList();
        foreach (var h in hosted) await h.StartAsync(default);
        await Task.Delay(500);   // let the consumer declare and bind its queue
        return new WorkerHost(services, hosted);
    }

    private sealed class WorkerHost(ServiceProvider services, List<IHostedService> hosted) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            foreach (var h in hosted) await h.StopAsync(default);
            await services.DisposeAsync();
        }
    }
}
