using Auth.Api.Hosting.KeyVault;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.CommandLine;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Configuration.Memory;
using Moq;

namespace Auth.UnitTests.Hosting.KeyVault;

/// <summary>
/// Providers are constructed and filled with <c>Set</c> only: nothing is loaded, so neither the process environment nor
/// any file is read.
/// </summary>
public sealed class SecretSourceGuardTests
{
    private const string PemKey = "Jwt:SigningKey:PrivateKeyPem";
    private const string Sentinel = "SENTINEL-SECRET-VALUE";

    private static readonly string[] _keys = ["Jwt:SigningKey:PrivateKeyPem", "ConnectionStrings:AuthDb"];

    private static FakeVaultConfigurationProvider Vault() => new(new Dictionary<string, string?>());

    private static void Ensure(params IConfigurationProvider[] providers)
    {
        var root = Mock.Of<IConfigurationRoot>(r => r.Providers == providers);
        SecretSourceGuard.EnsureVaultExclusive(root, _keys, provider => provider is FakeVaultConfigurationProvider);
    }

    private static T WithValue<T>(T provider, string key, string? value)
        where T : IConfigurationProvider
    {
        provider.Set(key, value);
        return provider;
    }

    public static TheoryData<string, Func<IConfigurationProvider>, string> OtherSources => new()
    {
        { "env", () => WithValue(new EnvironmentVariablesConfigurationProvider(), PemKey, Sentinel), "environment variables" },
        { "env with prefix", () => WithValue(new EnvironmentVariablesConfigurationProvider("ASPNETCORE_"), PemKey, Sentinel), "environment variables" },
        { "command line",() => WithValue(new CommandLineConfigurationProvider([]), PemKey, Sentinel), "the command line" },
        {
            "json",
            () => WithValue(new JsonConfigurationProvider(new JsonConfigurationSource { Path = "C:/some/dir/appsettings.Production.json" }), PemKey, Sentinel),
            "JSON file 'appsettings.Production.json'"
        },
        { "memory", () => WithValue(new MemoryConfigurationProvider(new MemoryConfigurationSource()), PemKey, Sentinel), "in-memory configuration" },
    };

    [Theory]
    [MemberData(nameof(OtherSources))]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void EnsureVaultExclusive_KeyAlsoSetByAnotherSource_FailsNamingKeySecretAndKindButNotTheValue(string name, Func<IConfigurationProvider> create, string kind)
    {
        _ = name;

        var exception = Should.Throw<KeyVaultStartupException>(() => Ensure(Vault(), create()));

        exception.Message.ShouldContain($"'{PemKey}'");
        exception.Message.ShouldContain("'Jwt--SigningKey--PrivateKeyPem'");
        exception.Message.ShouldContain(kind);
        exception.Message.ShouldNotContain(Sentinel);
        exception.InnerException.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void EnsureVaultExclusive_KeyOnTheCommandLine_FailsWithoutTheValue()
    {
        var commandLine = new CommandLineConfigurationProvider([$"--{PemKey}={Sentinel}"]);
        commandLine.Load();

        var exception = Should.Throw<KeyVaultStartupException>(() => Ensure(Vault(), commandLine));

        exception.Message.ShouldContain("the command line");
        exception.Message.ShouldNotContain(Sentinel);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void EnsureVaultExclusive_KeySetToAnEmptyString_StillFails()
    {
        var provider = WithValue(new MemoryConfigurationProvider(new MemoryConfigurationSource()), "ConnectionStrings:AuthDb", string.Empty);

        var exception = Should.Throw<KeyVaultStartupException>(() => Ensure(Vault(), provider));

        exception.Message.ShouldContain("'ConnectionStrings--AuthDb'");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void EnsureVaultExclusive_KeyDifferingOnlyInCase_StillFails()
    {
        var provider = WithValue(new MemoryConfigurationProvider(new MemoryConfigurationSource()), "jwt:signingkey:privatekeypem", Sentinel);

        Should.Throw<KeyVaultStartupException>(() => Ensure(Vault(), provider));
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void EnsureVaultExclusive_FirstKeyInListOrderIsReported()
    {
        var provider = new MemoryConfigurationProvider(new MemoryConfigurationSource());
        provider.Set("ConnectionStrings:AuthDb", "a");
        provider.Set(PemKey, "b");

        Should.Throw<KeyVaultStartupException>(() => Ensure(Vault(), provider))
            .Message.ShouldContain($"'{PemKey}'");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void EnsureVaultExclusive_SecretsOnlyInTheVault_Passes()
    {
        var vault = new FakeVaultConfigurationProvider(new Dictionary<string, string?> { [PemKey] = Sentinel, ["ConnectionStrings:AuthDb"] = Sentinel });
        vault.Load();

        Should.NotThrow(() => Ensure(vault, WithValue(new EnvironmentVariablesConfigurationProvider(), "Jwt:Issuer", "https://x")));
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void EnsureVaultExclusive_NonSecretKeysInOtherSources_Pass()
    {
        var provider = new MemoryConfigurationProvider(new MemoryConfigurationSource());
        provider.Set("Jwt:Issuer", "https://x");
        provider.Set("Jwt:SigningKey:Other", "y");
        provider.Set("ConnectionStrings:Other", "z");

        Should.NotThrow(() => Ensure(Vault(), provider));
    }
}
