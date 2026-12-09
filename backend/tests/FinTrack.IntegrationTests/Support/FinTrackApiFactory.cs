using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Messaging;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Testcontainers.PostgreSql;

namespace FinTrack.IntegrationTests.Support;

/// <summary>
/// Boots the real API in memory against a throwaway PostgreSQL container.
/// The outbox publisher is switched off so tests can assert on the outbox rows the API writes.
/// </summary>
// Any type from the API assembly works as the entry-point marker. Program can't be used directly because the
// worker services referenced by these tests also have a generated Program class.
public sealed class FinTrackApiFactory : WebApplicationFactory<FinTrack.Api.Security.TenantResolutionMiddleware>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();

    public string ConnectionString => _postgres.GetConnectionString();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("RabbitMq:Uri", "amqp://guest:guest@localhost:1");

        builder.ConfigureTestServices(services =>
        {
            var outbox = services.Single(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(OutboxPublisher));
            services.Remove(outbox);

            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
        });
    }

    public HttpClient ClientFor(Guid tenant, string user, params string[] roles)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-User", user);
        client.DefaultRequestHeaders.Add("X-Test-Roles", string.Join(',', roles));
        client.DefaultRequestHeaders.Add("X-Test-Tenant", tenant.ToString());
        return client;
    }

    public FinTrackDbContext Db(Guid? tenant = null) => Support.Db.Create(ConnectionString, tenant);

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _ = Server;   // start the host now so EnsureCreated + seeding run before the first test
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<FinTrackApiFactory>
{
    public const string Name = "FinTrack API";
}

public static class Roles
{
    public const string Admin = "fintrack-admin";
    public const string Accountant = "fintrack-accountant";
    public const string Viewer = "fintrack-viewer";
}

public static class HttpExtensions
{
    public static async Task<T> Read<T>(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(FinTrackApiFactory.Json))!;
}
