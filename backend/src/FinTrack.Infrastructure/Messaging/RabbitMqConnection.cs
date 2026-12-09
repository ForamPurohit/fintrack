using FinTrack.Contracts;
using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;

namespace FinTrack.Infrastructure.Messaging;

/// <summary>One long-lived connection per process, as RabbitMQ recommends; channels are per consumer/publisher.</summary>
public sealed class RabbitMqConnection : IDisposable
{
    private readonly Lazy<IConnection> _connection;

    public RabbitMqConnection(IConfiguration config)
    {
        var factory = new ConnectionFactory
        {
            Uri = new Uri(config["RabbitMq:Uri"] ?? "amqp://guest:guest@localhost:5672"),
            DispatchConsumersAsync = true,
            AutomaticRecoveryEnabled = true,
        };
        _connection = new Lazy<IConnection>(() => factory.CreateConnection(AppDomain.CurrentDomain.FriendlyName));
    }

    public IModel CreateChannel()
    {
        var channel = _connection.Value.CreateModel();
        channel.ExchangeDeclare(RoutingKeys.Exchange, ExchangeType.Topic, durable: true);
        return channel;
    }

    public void Dispose()
    {
        if (_connection.IsValueCreated) _connection.Value.Dispose();
    }
}
