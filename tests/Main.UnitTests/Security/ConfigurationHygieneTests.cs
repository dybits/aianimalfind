using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Main.Infrastructure.Auth;
using Main.Infrastructure.Persistence;
using Main.Infrastructure.Storage;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Configuration.UserSecrets;

namespace Main.UnitTests.Security;

/// <summary>
/// Main holds no secret and no Key Vault provider (ADR-0012 section 5, Gate 2 Q2): the settings files carry only the allowed
/// non-secret keys, the Development values pass the very validators that guard the start, and no source contains a credential
/// shape or the forbidden credential class. These are the automated forms of the greps in the plan.
/// </summary>
public sealed partial class ConfigurationHygieneTests
{
    private static readonly string[] _allowedKeys =
    [
        "Logging:",
        "Retention:",
        "AllowedHosts",
        "Database:ApplyMigrationsOnStartup",
        "ConnectionStrings:MainDb",
        "Storage:BlobEndpoint",
        "Storage:PhotosContainer",
        "Jwt:Issuer",
        "Jwt:Audience",
        "Jwt:InternalAudience",
        "Jwt:InternalCaller",
        "Jwt:ClockSkew",
        "AuthApi:BaseUrl",
        "Listings:",
        "Erasure:",
        "Email:",
        "ChipMatching:",
        "MatchEmails:",
        "MatchDisplay:",
        "RateLimiting:",
        "ForwardedHeaders:",
    ];

    private static readonly string[] _forbiddenKeyWords = ["KeyVault", "Secret", "Password", "ApiKey", "PrivateKey", "Certificate", "AccountKey", "SharedAccessSignature", "SasToken"];

    [GeneratedRegex(@"(""Email""\s*:\s*\{[^{}]*?)""SenderAddress""\s*:\s*""[^""]*""")]
    private static partial Regex SenderAddress();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(\.[A-Za-z0-9\-]+)+")]
    private static partial Regex EmailAddress();

    private static IEnumerable<string> Keys(JsonElement element, string prefix)
    {
        foreach (var property in element.EnumerateObject())
        {
            var key = prefix.Length == 0 ? property.Name : prefix + ":" + property.Name;
            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var nested in Keys(property.Value, key))
                {
                    yield return nested;
                }
            }
            else
            {
                yield return key;
            }
        }
    }

    private static IEnumerable<(string File, string Key)> SettingsKeys() =>
        Directory.EnumerateFiles(SourceTree.MainApi, "appsettings*.json")
            .SelectMany(file =>
            {
                using var document = JsonDocument.Parse(File.ReadAllText(file));
                return Keys(document.RootElement, string.Empty).Select(key => (Path.GetFileName(file), key)).ToList();
            });

    private static JsonElement Settings(string file)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(SourceTree.MainApi, file)));
        return document.RootElement.Clone();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void SettingsFiles_OnlyContainTheAllowedKeys()
    {
        var keys = SettingsKeys().ToList();

        keys.ShouldNotBeEmpty();
        keys.Where(k => !_allowedKeys.Any(prefix => k.Key.StartsWith(prefix, StringComparison.Ordinal))).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void SettingsFiles_HaveNoKeyThatLooksLikeASecretAndNoKeyVaultSection()
    {
        SettingsKeys()
            .Where(k => _forbiddenKeyWords.Any(word => k.Key.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void BaseSettings_CarryNoConnectionEndpointIssuerOrAuthAddress_SoAnUnconfiguredStartFailsClosed()
    {
        var keys = Keys(Settings("appsettings.json"), string.Empty).ToList();

        keys.ShouldNotContain("ConnectionStrings:MainDb");
        keys.ShouldNotContain(key => key.StartsWith("Storage:", StringComparison.Ordinal));
        keys.ShouldNotContain(key => key.StartsWith("Jwt:", StringComparison.Ordinal));
        keys.ShouldNotContain(key => key.StartsWith("AuthApi:", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void DevelopmentSettings_HoldTheValuesOfInfra003AndTheyPassTheStartGuards()
    {
        var development = Settings("appsettings.Development.json");
        var connection = development.GetProperty("ConnectionStrings").GetProperty("MainDb").GetString()!;
        var storage = development.GetProperty("Storage");
        var auth = development.GetProperty("AuthApi").GetProperty("BaseUrl").GetString()!;
        var jwt = development.GetProperty("Jwt");

        new MainConnectionStringValidator().Validate(null, new MainDatabaseOptions { ConnectionString = connection }).Succeeded.ShouldBeTrue();
        connection.ShouldContain("Authentication=Active Directory Default");
        connection.ShouldContain("Database=main");
        new StorageOptionsValidator().Validate(null, new StorageOptions
        {
            BlobEndpoint = storage.GetProperty("BlobEndpoint").GetString(),
            PhotosContainer = storage.GetProperty("PhotosContainer").GetString()!,
        }).Succeeded.ShouldBeTrue();
        storage.GetProperty("BlobEndpoint").GetString().ShouldBe("https://staianimalfinddevsdc3.blob.core.windows.net/");
        new AuthApiOptionsValidator().Validate(null, new AuthApiOptions { BaseUrl = auth }).Succeeded.ShouldBeTrue();
        auth.ShouldBe("https://localhost:7101/");
        new MainJwtOptionsValidator().Validate(null, new MainJwtOptions
        {
            Issuer = jwt.GetProperty("Issuer").GetString(),
            Audience = jwt.GetProperty("Audience").GetString(),
            InternalAudience = jwt.GetProperty("InternalAudience").GetString(),
            InternalCaller = jwt.GetProperty("InternalCaller").GetString(),
        }).Succeeded.ShouldBeTrue();
        jwt.GetProperty("Audience").GetString().ShouldBe("aianimalfind-api");
        jwt.GetProperty("InternalAudience").GetString().ShouldBe("aianimalfind-main-internal");
        jwt.GetProperty("InternalCaller").GetString().ShouldBe("service:auth");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void MigrationsAreNotAppliedAtStart_InAnySettingsFile()
    {
        foreach (var file in new[] { "appsettings.json", "appsettings.Development.json" })
        {
            Settings(file).GetProperty("Database").GetProperty("ApplyMigrationsOnStartup").GetBoolean().ShouldBeFalse(file);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void SettingsFiles_ContainNoEmailAddress()
    {
        foreach (var file in Directory.EnumerateFiles(SourceTree.MainApi, "appsettings*.json"))
        {
            // The only address a settings file may hold is the sender of the system e-mails (Email:SenderAddress, FEAT-011): a service
            // address such as DoNotReply@..., not a person's. Every other address is still refused.
            EmailAddress().Matches(SenderAddress().Replace(File.ReadAllText(file), "$1")).ShouldBeEmpty(file);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void NoMainAssemblyDeclaresAUserSecretsId()
    {
        foreach (var assembly in new[] { typeof(Main.Api.Hosting.MainProblems).Assembly, typeof(Main.Infrastructure.DependencyInjection).Assembly })
        {
            assembly.GetCustomAttribute<UserSecretsIdAttribute>().ShouldBeNull(assembly.GetName().Name);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void ProjectFiles_HaveNoUserSecretsIdAndNoKeyVaultPackage()
    {
        foreach (var project in Directory.EnumerateFiles(SourceTree.MainService, "*.csproj", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(project);
            text.ShouldNotContain("UserSecretsId", customMessage: project);
            text.ShouldNotContain("KeyVault", customMessage: project);
            text.ShouldNotContain("Azure.Extensions.AspNetCore.Configuration.Secrets", customMessage: project);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData("DefaultAzureCredential")]
    [InlineData("KeyVault")]
    [InlineData("AccountKey=")]
    [InlineData("SharedAccessSignature")]
    [InlineData("Password=")]
    [InlineData("Pwd=")]
    [InlineData("UserSecretsId")]
    [InlineData("PublicAccessType.Blob")]
    [InlineData("TODO")]
    public void MainSources_NeverMentionTheForbiddenCredentialShapes(string forbidden)
    {
        var offenders = SourceTree.ShippedFiles()
            .Where(path => File.ReadAllText(path).Contains(forbidden, StringComparison.OrdinalIgnoreCase))
            .Select(SourceTree.Relative)
            .ToList();

        offenders.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void MainSources_ContainNoSasQueryNoEmailAddressAndNoSqlBuiltFromStrings()
    {
        foreach (var path in SourceTree.ShippedFiles())
        {
            var text = File.ReadAllText(path);
            var name = SourceTree.Relative(path);

            Regex.IsMatch(text, "[?&]sig=").ShouldBeFalse($"{name}: SAS signature");
            Regex.IsMatch(text, @"ExecuteSqlRaw\(\$|FromSqlRaw\(\$|SqlQueryRaw\(\$").ShouldBeFalse($"{name}: interpolated raw SQL");
            if (!name.EndsWith(".json", StringComparison.Ordinal))
            {
                EmailAddress().Matches(text).Where(m => !m.Value.EndsWith("@example.com", StringComparison.Ordinal) && !m.Value.StartsWith('@'))
                    .ShouldBeEmpty(name);
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Time")]
    public void MainSources_UseTimeProviderOnlyNeverTheSystemClock()
    {
        foreach (var path in SourceTree.ShippedFiles().Where(p => p.EndsWith(".cs", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(path);
            Regex.IsMatch(text, @"DateTime\.(Now|UtcNow)|DateTimeOffset\.(Now|UtcNow)").ShouldBeFalse(SourceTree.Relative(path));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void VersionSevenGuidsAreCreatedOnlyByTheOutboxWriter()
    {
        var offenders = SourceTree.ShippedFiles()
            .Where(p => p.EndsWith(".cs", StringComparison.Ordinal) && !p.EndsWith("OutboxWriter.cs", StringComparison.Ordinal))
            .Where(p => Regex.IsMatch(File.ReadAllText(p), @"Guid\.CreateVersion7\("))
            .Select(SourceTree.Relative);

        offenders.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void EveryAllowAnonymousInTheEndpointsHasAReasonInAComment()
    {
        foreach (var path in SourceTree.ShippedFiles().Where(p => p.EndsWith(".cs", StringComparison.Ordinal)))
        {
            var lines = File.ReadAllLines(path);
            for (var index = 0; index < lines.Length; index++)
            {
                if (!lines[index].Contains(".AllowAnonymous()", StringComparison.Ordinal))
                {
                    continue;
                }

                // The reason is a comment on the same line or in the three lines above (the call may be a fluent chain).
                var documented = Enumerable.Range(Math.Max(0, index - 3), Math.Min(index, 3) + 1)
                    .Any(line => lines[line].Contains("//", StringComparison.Ordinal));
                documented.ShouldBeTrue($"{SourceTree.Relative(path)}:{index + 1} needs a reason");
            }
        }
    }
}
