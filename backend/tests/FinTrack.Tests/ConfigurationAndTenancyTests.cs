using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Tenancy;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace FinTrack.Tests;

public class ConfigurationAndTenancyTests
{
    [Fact]
    public async Task Vault_is_skipped_when_not_configured()
    {
        var config = new ConfigurationManager();
        config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = "from-appsettings" });

        await config.AddVaultSecretsAsync();

        config.GetConnectionString("Default").Should().Be("from-appsettings");
    }

    [Fact]
    public void Tenant_context_starts_empty_and_can_be_set()
    {
        var ctx = new TenantContext();
        ctx.TenantId.Should().BeNull();

        var id = Guid.NewGuid();
        ctx.Set(id);
        ctx.TenantId.Should().Be(id);
    }
}
