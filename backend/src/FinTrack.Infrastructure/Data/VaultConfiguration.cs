using Microsoft.Extensions.Configuration;
using VaultSharp;
using VaultSharp.V1.AuthMethods.Token;

namespace FinTrack.Infrastructure.Data;

/// <summary>
/// Loads secrets from HashiCorp Vault (KV v2) into configuration at startup.
/// When VAULT_ADDR / VAULT_TOKEN are not set, configuration falls back to appsettings and env vars.
/// </summary>
public static class VaultConfiguration
{
    public static async Task AddVaultSecretsAsync(this ConfigurationManager config, string secretPath = "fintrack")
    {
        var address = config["VAULT_ADDR"];
        var token = config["VAULT_TOKEN"];
        if (string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(token)) return;

        var client = new VaultClient(new VaultClientSettings(address, new TokenAuthMethodInfo(token)));
        var secret = await client.V1.Secrets.KeyValue.V2.ReadSecretAsync(path: secretPath, mountPoint: "secret");

        // Vault keys use "__" as the section separator, e.g. ConnectionStrings__Default
        var values = secret.Data.Data.ToDictionary(
            kv => kv.Key.Replace("__", ":"),
            kv => kv.Value?.ToString());
        config.AddInMemoryCollection(values);
    }
}
