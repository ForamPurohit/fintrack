using FinTrack.Infrastructure;
using FinTrack.Infrastructure.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace FinTrack.IntegrationTests.Support;

/// <summary>PostgreSQL + RabbitMQ containers and a DI container shaped like the worker services.</summary>
public sealed class WorkerFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder().WithImage("rabbitmq:3.13-alpine").Build();

    public string ConnectionString => _postgres.GetConnectionString();
    public string RabbitUri => _rabbit.GetConnectionString();

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _rabbit.StartAsync());
        await using var db = Db();
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _postgres.DisposeAsync();
        await _rabbit.DisposeAsync();
    }

    public FinTrackDbContext Db(Guid? tenant = null) => Support.Db.Create(ConnectionString, tenant);

    public IConfiguration Configuration(Dictionary<string, string?>? extra = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = ConnectionString,
            ["RabbitMq:Uri"] = RabbitUri,
        };
        foreach (var (k, v) in extra ?? new Dictionary<string, string?>()) values[k] = v;
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    public ServiceProvider Services(Action<IServiceCollection>? configure = null)
    {
        var config = Configuration();
        var services = new ServiceCollection();
        services.AddSingleton(config);
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddFinTrackInfrastructure(config);
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }
}

[CollectionDefinition(Name)]
public sealed class WorkerCollection : ICollectionFixture<WorkerFixture>
{
    public const string Name = "FinTrack workers";
}
