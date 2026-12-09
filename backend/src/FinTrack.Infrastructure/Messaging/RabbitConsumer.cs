using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace FinTrack.Infrastructure.Messaging;

/// <summary>
/// Base class for queue consumers: declares the queue and its dead-letter queue, binds routing keys,
/// applies prefetch, wraps each message in a trace span, and acks on success / dead-letters on failure.
/// Derived classes only implement <see cref="HandleAsync"/>.
/// </summary>
public abstract class RabbitConsumer(RabbitMqConnection rabbit, ILogger logger) : BackgroundService
{
    private const string DeadLetterExchange = "fintrack.dlx";
    private IModel? _channel;

    protected abstract string QueueName { get; }
    protected abstract IReadOnlyList<string> RoutingKeys { get; }
    protected abstract ActivitySource Tracing { get; }
    protected virtual ushort Prefetch => 10;

    protected abstract Task HandleAsync(string routingKey, ReadOnlyMemory<byte> body, CancellationToken ct);

    protected override Task ExecuteAsync(CancellationToken ct)
    {
        _channel = rabbit.CreateChannel();
        var dlq = QueueName + ".dlq";

        _channel.ExchangeDeclare(DeadLetterExchange, ExchangeType.Direct, durable: true);
        _channel.QueueDeclare(dlq, durable: true, exclusive: false, autoDelete: false);
        _channel.QueueBind(dlq, DeadLetterExchange, routingKey: QueueName);

        _channel.QueueDeclare(QueueName, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object>
            {
                ["x-dead-letter-exchange"] = DeadLetterExchange,
                ["x-dead-letter-routing-key"] = QueueName,
            });
        foreach (var key in RoutingKeys)
            _channel.QueueBind(QueueName, global::FinTrack.Contracts.RoutingKeys.Exchange, key);
        _channel.BasicQos(0, Prefetch, global: false);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.Received += async (_, ea) =>
        {
            using var activity = Tracing.StartActivity($"consume {ea.RoutingKey}", ActivityKind.Consumer);
            activity?.SetTag("messaging.message_id", ea.BasicProperties?.MessageId);
            // Copy the body: RabbitMQ.Client reuses the buffer once the handler yields.
            var body = ea.Body.ToArray();
            try
            {
                await HandleAsync(ea.RoutingKey, body, ct);
                _channel.BasicAck(ea.DeliveryTag, multiple: false);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to handle {RoutingKey} {MessageId}; dead-lettering", ea.RoutingKey, ea.BasicProperties?.MessageId);
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                _channel.BasicNack(ea.DeliveryTag, multiple: false, requeue: false);
            }
        };
        _channel.BasicConsume(QueueName, autoAck: false, consumer);
        logger.LogInformation("Consuming {Queue} ({Keys})", QueueName, string.Join(", ", RoutingKeys));
        return Task.CompletedTask;
    }

    public override void Dispose()
    {
        _channel?.Dispose();
        base.Dispose();
    }
}
