using System.Text;
using FinTrack.Contracts;
using FinTrack.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace FinTrack.Infrastructure.Messaging;

/// <summary>
/// Polls the outbox and publishes pending messages with publisher confirms.
/// Delivery is at-least-once; consumers stay idempotent through the processed_messages inbox.
/// </summary>
public sealed class OutboxPublisher(
    IServiceScopeFactory scopes, RabbitMqConnection rabbit, ILogger<OutboxPublisher> log) : BackgroundService
{
    private const int BatchSize = 50;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        using var channel = rabbit.CreateChannel();
        channel.ConfirmSelect();

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var published = await PublishBatchAsync(channel, ct);
                if (published > 0) log.LogInformation("Published {Count} outbox messages", published);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogError(ex, "Outbox publish cycle failed; retrying");
            }

            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    /// <summary>Publishes one batch and marks it as sent. Returns the number of messages published.</summary>
    internal async Task<int> PublishBatchAsync(IModel channel, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinTrackDbContext>();

        // A retrying execution strategy does not allow ad-hoc transactions, so the whole unit of work
        // runs inside the strategy and is retried as one block on transient failures.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // FOR UPDATE SKIP LOCKED lets several replicas share the outbox without double-sending.
            var batch = await db.Outbox
                .FromSqlRaw("""
                    SELECT * FROM outbox_messages
                    WHERE "PublishedAt" IS NULL
                    ORDER BY "CreatedAt"
                    LIMIT {0}
                    FOR UPDATE SKIP LOCKED
                    """, BatchSize)
                .ToListAsync(ct);

            foreach (var msg in batch)
            {
                var props = channel.CreateBasicProperties();
                props.MessageId = msg.Id.ToString();
                props.ContentType = "application/json";
                props.Persistent = true;
                channel.BasicPublish(RoutingKeys.Exchange, msg.RoutingKey, props, Encoding.UTF8.GetBytes(msg.Payload));
                msg.Attempts++;
            }

            if (batch.Count > 0)
            {
                channel.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));
                foreach (var msg in batch) msg.PublishedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            return batch.Count;
        });
    }
}
