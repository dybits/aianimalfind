using Microsoft.Extensions.Configuration;

namespace Main.UnitTests.TestSupport;

/// <summary>In-memory configuration for tests: a valid, credential-free Main configuration that the tests then override.</summary>
internal static class TestConfiguration
{
    /// <summary>A connection string the validator accepts: Entra authentication, no credential, a host that does not exist.</summary>
    public const string ValidConnectionString = "Server=tcp:db.example,1433;Database=main;Authentication=Active Directory Default;Encrypt=True";

    public const string ValidBlobEndpoint = "https://stexample.blob.core.windows.net/";

    public static Dictionary<string, string?> Defaults() => new()
    {
        ["ConnectionStrings:MainDb"] = ValidConnectionString,
        ["Storage:BlobEndpoint"] = ValidBlobEndpoint,
        ["Storage:PhotosContainer"] = "photos",
        ["Jwt:Issuer"] = "https://localhost:7101",
        ["Jwt:Audience"] = "aianimalfind-api",
        ["AuthApi:BaseUrl"] = "https://localhost:7101/",
    };

    /// <summary>The defaults plus the given overrides; a <see langword="null"/> value removes the key.</summary>
    public static IConfiguration Build(params (string Key, string? Value)[] overrides)
    {
        var values = Defaults();
        foreach (var (key, value) in overrides)
        {
            values[key] = value;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}
