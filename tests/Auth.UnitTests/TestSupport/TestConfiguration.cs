using Microsoft.Extensions.Configuration;

namespace Auth.UnitTests.TestSupport;

/// <summary>Builds in-memory configuration for tests. Nothing is read from files, environment, user-secrets or Key Vault.</summary>
internal static class TestConfiguration
{
    /// <summary>A syntactically valid connection string that is never opened.</summary>
    public const string UnusedConnectionString = "Server=tcp:db.example,1433;Database=auth";

    /// <summary>
    /// A complete valid configuration (database, issuer and a generated signing key). An override value of
    /// <see langword="null"/> removes the key.
    /// </summary>
    public static IConfiguration Build(IDictionary<string, string?>? overrides = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:AuthDb"] = UnusedConnectionString,
            ["Jwt:Issuer"] = TestSigningKeys.Issuer,
            ["Jwt:SigningKey:PrivateKeyPem"] = TestSigningKeys.ActivePrivatePem,
            ["Jwt:Audience"] = "aianimalfind-api",
            ["Erasure:MainBaseUrl"] = "https://main.test",
            ["Erasure:ServiceTokenAudience"] = "aianimalfind-main-internal",
            ["Erasure:RetryBackoff:0"] = "00:01:00",
            ["Erasure:RetryBackoff:1"] = "00:05:00",
            ["Email:Provider"] = "Pickup",
            ["Email:SenderAddress"] = "DoNotReply@aianimalfind.example",
            ["Email:WebBaseUrl"] = "https://localhost:7201",
            ["Email:MaxPerMinute"] = "1",
            ["Email:MaxPerHour"] = "2",
        };

        if (overrides is not null)
        {
            foreach (var (key, value) in overrides)
            {
                values[key] = value;
            }
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}
