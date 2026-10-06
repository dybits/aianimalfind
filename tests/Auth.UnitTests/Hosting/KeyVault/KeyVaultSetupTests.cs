using Auth.Api.Hosting.KeyVault;
using Auth.UnitTests.TestSupport;
using Azure;
using Azure.Core;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Hosting.KeyVault;

/// <summary>
/// The vault decision logic is tested through a strict mock of the connector seam and a mock credential: no real client,
/// credential or network is involved, and the URI is a placeholder that does not exist.
/// </summary>
public sealed class KeyVaultSetupTests
{
    private const string PlaceholderUri = "https://kv-unit-test.vault.azure.net/";
    private const string PemKey = "Jwt:SigningKey:PrivateKeyPem";
    private const string ConnectionKey = "ConnectionStrings:AuthDb";

    private readonly Mock<IKeyVaultConfigurationConnector> _connector = new(MockBehavior.Strict);
    private readonly TokenCredential _credential = new Mock<TokenCredential>(MockBehavior.Strict).Object;
    private int _credentialFactoryCalls;

    private Func<IHostEnvironment, TokenCredential> CredentialFactory => _ =>
    {
        _credentialFactoryCalls++;
        return _credential;
    };

    private static IHostEnvironment Environment(string name) => Mock.Of<IHostEnvironment>(e => e.EnvironmentName == name);

    private static ConfigurationManager Configuration(string? vaultUri = PlaceholderUri)
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["KeyVault:Uri"] = vaultUri });
        return configuration;
    }

    private KeyVaultLoadReport Run(ConfigurationManager configuration, string environment = "Development") =>
        KeyVaultSetup.AddAuthKeyVault(configuration, Environment(environment), _connector.Object, CredentialFactory, new FakeTimeProvider());

    /// <summary>
    /// A fake vault that behaves like the real provider: it holds the given (enabled) secrets plus a foreign one, and
    /// loads only those for which the manager's <c>Load</c> says yes. A wrong or empty allow-list therefore fails tests.
    /// </summary>
    private void SetupVaultThatHolds(params string[] configurationKeys)
    {
        const string foreignSecret = "ForwardedHeaders--KnownIPNetworks--0";
        _connector
            .Setup(c => c.Add(It.IsAny<IConfigurationBuilder>(), It.IsAny<Uri>(), It.IsAny<TokenCredential>(), It.IsAny<KeyVaultSecretManager>()))
            .Callback<IConfigurationBuilder, Uri, TokenCredential, KeyVaultSecretManager>((builder, _, _, manager) =>
            {
                var secretNames = configurationKeys
                    .Select(key => key.Replace(":", "--", StringComparison.Ordinal))
                    .Append(foreignSecret);

                var values = new Dictionary<string, string?>();
                foreach (var secretName in secretNames)
                {
                    if (!manager.Load(new SecretProperties(secretName) { Enabled = true }))
                    {
                        continue;
                    }

                    values[manager.GetKey(new KeyVaultSecret(secretName, "placeholder"))] = "placeholder";
                }

                builder.Add(new FakeVaultConfigurationSource(values));
            });
        _connector
            .Setup(c => c.IsVaultProvider(It.IsAny<IConfigurationProvider>()))
            .Returns<IConfigurationProvider>(provider => provider is FakeVaultConfigurationProvider);
    }

    private void SetupConnectorThatAdds(params IConfigurationSource[] sources)
    {
        _connector
            .Setup(c => c.Add(It.IsAny<IConfigurationBuilder>(), It.IsAny<Uri>(), It.IsAny<TokenCredential>(), It.IsAny<KeyVaultSecretManager>()))
            .Callback<IConfigurationBuilder, Uri, TokenCredential, KeyVaultSecretManager>((builder, _, _, _) =>
            {
                foreach (var source in sources)
                {
                    builder.Add(source);
                }
            });
        _connector
            .Setup(c => c.IsVaultProvider(It.IsAny<IConfigurationProvider>()))
            .Returns<IConfigurationProvider>(provider => provider is FakeVaultConfigurationProvider);
    }

    private void SetupVaultThatThrows(Exception exception)
    {
        _connector
            .Setup(c => c.Add(It.IsAny<IConfigurationBuilder>(), It.IsAny<Uri>(), It.IsAny<TokenCredential>(), It.IsAny<KeyVaultSecretManager>()))
            .Throws(exception);
    }

    [Theory]
    [InlineData("Development", null)]
    [InlineData("Production", null)]
    [InlineData("Development", " ")]
    [InlineData("Production", "")]
    [InlineData("Production", "http://kv-unit-test.vault.azure.net/")]
    [InlineData("Development", "https://evil.example/")]
    [Trait("AC", "FEAT-002/US-1/S3")]
    [Trait("AC", "FEAT-002/US-1/S9")]
    public void AddAuthKeyVault_UriMissingOrInvalid_FailsBeforeTheCredentialOrTheConnectorIsUsed(string environment, string? uri)
    {
        var exception = Should.Throw<KeyVaultStartupException>(() => Run(Configuration(uri), environment));

        exception.Message.ShouldContain("'KeyVault:Uri'");
        _credentialFactoryCalls.ShouldBe(0);
        _connector.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S1")]
    [Trait("AC", "FEAT-002/US-1/S9")]
    public void AddAuthKeyVault_ValidUri_CallsTheConnectorOnceWithTheUriTheCredentialAndTheAllowListManager()
    {
        SetupVaultThatHolds(PemKey, ConnectionKey);

        Run(Configuration());

        _credentialFactoryCalls.ShouldBe(1);
        _connector.Verify(
            c => c.Add(
                It.IsAny<IConfigurationBuilder>(),
                It.Is<Uri>(uri => uri.ToString() == PlaceholderUri),
                It.Is<TokenCredential>(credential => ReferenceEquals(credential, _credential)),
                It.IsAny<AllowListSecretManager>()),
            Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S1")]
    public void AddAuthKeyVault_HandsTheEnvironmentToTheCredentialFactory()
    {
        SetupVaultThatHolds(PemKey, ConnectionKey);
        IHostEnvironment? received = null;
        var production = Environment("Production");

        KeyVaultSetup.AddAuthKeyVault(
            Configuration(),
            production,
            _connector.Object,
            environment =>
            {
                received = environment;
                return _credential;
            },
            new FakeTimeProvider());

        received.ShouldBeSameAs(production);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S1")]
    [Trait("AC", "FEAT-002/US-1/S8")]
    public void AddAuthKeyVault_Loaded_ReportsHostAndKeyNamesOnly()
    {
        SetupVaultThatHolds(PemKey, ConnectionKey);

        var report = Run(Configuration());

        report.VaultHost.ShouldBe("kv-unit-test.vault.azure.net");
        report.ConfigurationKeys.ShouldBe([PemKey, ConnectionKey]);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S1")]
    public void AddAuthKeyVault_Loaded_MakesTheVaultValuesAvailableInTheConfiguration()
    {
        SetupVaultThatHolds(PemKey, ConnectionKey);
        var configuration = Configuration();

        Run(configuration);

        configuration[PemKey].ShouldBe("placeholder");
        configuration[ConnectionKey].ShouldBe("placeholder");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S4")]
    public void AddAuthKeyVault_SecretNotLoadedByTheVault_IsAbsentFromTheReport()
    {
        SetupVaultThatHolds(ConnectionKey);

        var report = Run(Configuration());

        report.ConfigurationKeys.ShouldBe([ConnectionKey]);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void AddAuthKeyVault_SecretAlsoInAnotherSource_Fails()
    {
        SetupVaultThatHolds(PemKey, ConnectionKey);
        var configuration = Configuration();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [PemKey] = "SENTINEL-SECRET-VALUE" });

        var exception = Should.Throw<KeyVaultStartupException>(() => Run(configuration));

        exception.Message.ShouldContain(PemKey);
        exception.Message.ShouldNotContain("SENTINEL");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S5")]
    public void AddAuthKeyVault_VaultAnswers403_FailsWithTheMappedMessage()
    {
        SetupVaultThatThrows(new RequestFailedException(403, "SDK-SENTINEL", "Forbidden", null));

        var exception = Should.Throw<KeyVaultStartupException>(() => Run(Configuration()));

        exception.Message.ShouldContain("kv-unit-test.vault.azure.net");
        exception.Message.ShouldContain("HTTP 403, Forbidden");
        exception.Message.ShouldNotContain("SENTINEL");
        exception.InnerException.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S5")]
    public void AddAuthKeyVault_NoCredentialAvailable_FailsWithTheAzLoginHint()
    {
        SetupVaultThatThrows(new AggregateException(new Azure.Identity.CredentialUnavailableException("SDK-SENTINEL")));

        var exception = Should.Throw<KeyVaultStartupException>(() => Run(Configuration()));

        exception.Message.ShouldContain("az login");
        exception.Message.ShouldNotContain("SENTINEL");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S5")]
    public void AddAuthKeyVault_VaultUnreachable_FailsWithUnreachable()
    {
        SetupVaultThatThrows(new HttpRequestException("SDK-SENTINEL"));

        Should.Throw<KeyVaultStartupException>(() => Run(Configuration())).Message.ShouldContain("unreachable");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S5")]
    public void AddAuthKeyVault_UnknownException_IsRethrownUnchanged()
    {
        var bug = new FormatException("a bug, not a configuration problem");
        SetupVaultThatThrows(bug);

        var thrown = Should.Throw<FormatException>(() => Run(Configuration()));

        thrown.ShouldBeSameAs(bug);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S2")]
    public void AddAuthKeyVault_ForeignSecretInTheVault_IsNotLoadedIntoTheConfiguration()
    {
        SetupVaultThatHolds(PemKey, ConnectionKey);
        var configuration = Configuration();

        Run(configuration);

        configuration["ForwardedHeaders:KnownIPNetworks:0"].ShouldBeNull();
        configuration[PemKey].ShouldBe("placeholder");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S2")]
    public void AddAuthKeyVault_TheManagerHandedToTheConnector_AllowsExactlyTheDeclaredSecrets()
    {
        KeyVaultSecretManager? received = null;
        _connector
            .Setup(c => c.Add(It.IsAny<IConfigurationBuilder>(), It.IsAny<Uri>(), It.IsAny<TokenCredential>(), It.IsAny<KeyVaultSecretManager>()))
            .Callback<IConfigurationBuilder, Uri, TokenCredential, KeyVaultSecretManager>((builder, _, _, manager) =>
            {
                received = manager;
                builder.Add(new FakeVaultConfigurationSource(new Dictionary<string, string?>()));
            });
        _connector
            .Setup(c => c.IsVaultProvider(It.IsAny<IConfigurationProvider>()))
            .Returns<IConfigurationProvider>(provider => provider is FakeVaultConfigurationProvider);

        Run(Configuration());

        var manager = received.ShouldNotBeNull();
        manager.Load(new SecretProperties("Jwt--SigningKey--PrivateKeyPem") { Enabled = true }).ShouldBeTrue();
        manager.Load(new SecretProperties("ConnectionStrings--AuthDb") { Enabled = true }).ShouldBeTrue();
        manager.Load(new SecretProperties("ForwardedHeaders--KnownIPNetworks--0") { Enabled = true }).ShouldBeFalse();
        manager.Load(new SecretProperties("Jwt--SigningKey--PrivateKeyPem") { Enabled = false }).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void AddAuthKeyVault_ConnectorAddsNoProvider_Fails()
    {
        SetupConnectorThatAdds();

        Should.Throw<KeyVaultStartupException>(() => Run(Configuration())).Message.ShouldContain("exactly one");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void AddAuthKeyVault_ConnectorAddsTwoProviders_Fails()
    {
        var empty = new Dictionary<string, string?>();
        SetupConnectorThatAdds(new FakeVaultConfigurationSource(empty), new FakeVaultConfigurationSource(empty));

        Should.Throw<KeyVaultStartupException>(() => Run(Configuration())).Message.ShouldContain("exactly one");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void AddAuthKeyVault_ConnectorAddsAProviderThatIsNotTheVaultProvider_Fails()
    {
        SetupConnectorThatAdds(new MemoryConfigurationSource());

        Should.Throw<KeyVaultStartupException>(() => Run(Configuration())).Message.ShouldContain("exactly one");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void AddAuthKeyVault_AnEarlierProviderOfTheVaultTypeHoldingASecretKey_IsNotTrustedByType()
    {
        // As if a second, unfiltered vault provider had been added earlier (a copy-paste AddAzureKeyVault call).
        SetupVaultThatHolds(PemKey, ConnectionKey);
        var configuration = Configuration();
        ((IConfigurationBuilder)configuration).Add(new FakeVaultConfigurationSource(new Dictionary<string, string?> { [PemKey] = "SENTINEL-SECRET-VALUE" }));

        var exception = Should.Throw<KeyVaultStartupException>(() => Run(configuration));

        exception.Message.ShouldContain(PemKey);
        exception.Message.ShouldContain("FakeVaultConfigurationProvider");
        exception.Message.ShouldNotContain("SENTINEL");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void EnsureVaultIsLastSource_VaultStillLast_Passes()
    {
        SetupVaultThatHolds(PemKey, ConnectionKey);
        var configuration = Configuration();
        var report = Run(configuration);

        Should.NotThrow(() => KeyVaultSetup.EnsureVaultIsLastSource(configuration, report));
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void EnsureVaultIsLastSource_ASourceWasAddedAfterTheVault_Fails()
    {
        SetupVaultThatHolds(PemKey, ConnectionKey);
        var configuration = Configuration();
        var report = Run(configuration);
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [PemKey] = "SENTINEL-SECRET-VALUE" });

        var exception = Should.Throw<KeyVaultStartupException>(() => KeyVaultSetup.EnsureVaultIsLastSource(configuration, report));

        exception.Message.ShouldContain("after Azure Key Vault");
        exception.Message.ShouldNotContain("SENTINEL");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void EnsureVaultIsLastSource_ReportWithoutAVaultProvider_Fails()
    {
        var configuration = Configuration();

        Should.Throw<KeyVaultStartupException>(
            () => KeyVaultSetup.EnsureVaultIsLastSource(configuration, new KeyVaultLoadReport("kv-unit-test.vault.azure.net", [])));
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S9")]
    public void TestConfiguration_NeverSetsAVaultUri()
    {
        TestConfiguration.Build()["KeyVault:Uri"].ShouldBeNull();
    }
}
