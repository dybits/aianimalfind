using Azure.Core;

namespace Auth.Api.Hosting.KeyVault;

/// <summary>
/// Adds Azure Key Vault as the source of Auth's secrets (ADR-0007, ADR-0008). Must be the first thing after
/// <c>CreateBuilder</c>, before logging or services read configuration. Every failure is fail-closed.
/// </summary>
internal static class KeyVaultSetup
{
    /// <summary>
    /// Reads the vault named by <c>KeyVault:Uri</c> with the explicit credential chain and registers the
    /// <see cref="KeyVaultLoadReport"/> for the start-up log.
    /// </summary>
    /// <param name="builder">The web application builder.</param>
    public static WebApplicationBuilder AddAuthKeyVault(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var report = AddAuthKeyVault(
            builder.Configuration,
            builder.Environment,
            new AzureKeyVaultConfigurationConnector(),
            KeyVaultCredentialFactory.Create,
            TimeProvider.System);
        builder.Services.AddSingleton(report);
        return builder;
    }

    /// <summary>The testable core: connector, credential factory and clock are injected.</summary>
    internal static KeyVaultLoadReport AddAuthKeyVault(
        ConfigurationManager configuration,
        IHostEnvironment environment,
        IKeyVaultConfigurationConnector connector,
        Func<IHostEnvironment, TokenCredential> credentialFactory,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(connector);
        ArgumentNullException.ThrowIfNull(credentialFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        // 1. The URI is checked before any credential is created or any network call is made.
        var vaultUri = KeyVaultUriValidator.Validate(configuration[KeyVaultUriValidator.ConfigurationKey]);

        // 2.-3. Credential chain and allow-list.
        var credential = credentialFactory(environment);
        var manager = new AllowListSecretManager(AuthSecrets.ConfigurationKeys, timeProvider);

        // 4. The provider loads synchronously inside Add. Exactly one new provider must appear: it is "the vault".
        IConfigurationRoot root = configuration;
        var providersBefore = root.Providers.ToList();
        try
        {
            connector.Add(configuration, vaultUri, credential, manager);
        }
        catch (Exception exception)
        {
            var mapped = KeyVaultErrorMapper.Map(exception, vaultUri.Host);
            if (mapped is null)
            {
                throw;
            }

            throw mapped;
        }

        var vaultProvider = FindAddedVaultProvider(root, providersBefore, connector);

        // 5. No other source may hold a secret key; the vault is identified by reference, not by type.
        SecretSourceGuard.EnsureVaultExclusive(
            root,
            AuthSecrets.ConfigurationKeys,
            provider => ReferenceEquals(provider, vaultProvider));

        return new KeyVaultLoadReport(vaultUri.Host, manager.LoadedKeys) { VaultProvider = vaultProvider };
    }

    /// <summary>
    /// Run after <c>Build()</c>: the vault provider must still be the last configuration source. A source added after it
    /// would outrank the vault and could override a secret key without the guard ever seeing it.
    /// </summary>
    /// <param name="configuration">The built application's configuration.</param>
    /// <param name="report">The report returned by <c>AddAuthKeyVault</c>.</param>
    internal static void EnsureVaultIsLastSource(IConfigurationRoot configuration, KeyVaultLoadReport report)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(report);

        var last = configuration.Providers.LastOrDefault();
        if (last is null || !ReferenceEquals(last, report.VaultProvider))
        {
            throw new KeyVaultStartupException(
                "A configuration source was added after Azure Key Vault and would outrank it. " +
                "AddAuthKeyVault must be the last configuration source; add other sources before it.");
        }
    }

    /// <summary>Wiring check after <see cref="AddAuthKeyVault(WebApplicationBuilder)"/> and <c>Build()</c>.</summary>
    /// <param name="app">The built application.</param>
    public static void EnsureKeyVaultIsLastSource(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        EnsureVaultIsLastSource((IConfigurationRoot)app.Configuration, app.Services.GetRequiredService<KeyVaultLoadReport>());
    }

    private static IConfigurationProvider FindAddedVaultProvider(
        IConfigurationRoot configuration,
        IReadOnlyCollection<IConfigurationProvider> providersBefore,
        IKeyVaultConfigurationConnector connector)
    {
        var added = configuration.Providers.Where(provider => !providersBefore.Contains(provider)).ToList();
        if (added.Count != 1 || !connector.IsVaultProvider(added[0]))
        {
            throw new KeyVaultStartupException(
                $"Azure Key Vault must add exactly one configuration provider, but {added.Count} were added or the provider is not the vault provider. " +
                "This is a programming error in the vault set-up.");
        }

        return added[0];
    }
}
