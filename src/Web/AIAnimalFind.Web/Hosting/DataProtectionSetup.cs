using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// The Data Protection key ring of Web (FEAT-018, ADR-0028). Hosted: the ring is an XML blob in Blob Storage, wrapped by a Key Vault key, reached with the
/// ADR-0008 credential chain (no secret anywhere), so sign-in cookies and antiforgery tokens survive scale-to-zero and a new revision. Development with
/// nothing configured keeps the local default ring and touches no Azure resource.
/// </summary>
internal static class DataProtectionSetup
{
    /// <summary>The application name that isolates the protected data of Web from other apps sharing a store.</summary>
    internal const string ApplicationName = "AIAnimalFind.Web";

    /// <summary>Adds Data Protection, its options (validated on start) and the start-up check. Nothing connects to Azure here.</summary>
    public static IServiceCollection AddWebDataProtection(this IServiceCollection services, IConfiguration configuration, IHostEnvironment? environment = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<WebDataProtectionOptions>()
            .Bind(configuration.GetSection(WebDataProtectionOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<WebDataProtectionOptions>>(new WebDataProtectionOptionsValidator(environment));
        services.TryAddSingleton<IKeyRingCheck, KeyRingCheck>();

        var builder = services.AddDataProtection().SetApplicationName(ApplicationName);

        var blobUri = configuration[WebDataProtectionOptions.BlobUriKey];
        var keyUri = configuration[WebDataProtectionOptions.KeyUriKey];
        if (!WebDataProtectionOptionsValidator.IsHttpsAddress(blobUri) || !WebDataProtectionOptionsValidator.IsHttpsAddress(keyUri))
        {
            // Nothing (or something unusable) is configured: the options validator decides whether that is acceptable (Development) or ends the start.
            return services;
        }

        var development = environment is null || environment.IsDevelopment();
        var credential = WebCredentialFactory.Create(development);
        builder.PersistKeysToAzureBlobStorage(new Uri(blobUri!.Trim()), credential)
            .ProtectKeysWithAzureKeyVault(new Uri(keyUri!.Trim()), credential);

        if (development)
        {
            services.AddOptions<KeyManagementOptions>().PostConfigure<ILoggerFactory>(ApplyDevelopmentFallback);
        }

        return services;
    }

    /// <summary>
    /// Runs the key ring check at start-up. Hosted (or with Azure addresses set in Development) it always runs; a failure ends the start with one
    /// value-free line, except in Development where it is logged and the local ring is used. Development with nothing configured does nothing.
    /// </summary>
    public static async Task EnsureKeyRingIsUsableAsync(this IServiceProvider services, IHostEnvironment environment, IConfiguration configuration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(configuration);

        var configured = !string.IsNullOrWhiteSpace(configuration[WebDataProtectionOptions.BlobUriKey]) || !string.IsNullOrWhiteSpace(configuration[WebDataProtectionOptions.KeyUriKey]);
        if (environment.IsDevelopment() && !configured)
        {
            return;
        }

        try
        {
            await services.GetRequiredService<IKeyRingCheck>().CheckAsync(cancellationToken);
        }
        catch (KeyRingUnusableException exception) when (environment.IsDevelopment())
        {
            DataProtectionLog.FellBackInDevelopment(services.GetRequiredService<ILoggerFactory>().CreateLogger("AIAnimalFind.Web.DataProtection"), exception.Reason);
        }
        catch (KeyRingUnusableException exception)
        {
            throw new StartupConfigurationException(
                $"The Data Protection key ring cannot be used ({exception.Reason}). Check {WebDataProtectionOptions.BlobUriKey}, {WebDataProtectionOptions.KeyUriKey} and the roles of the Web identity.");
        }
    }

    private static void ApplyDevelopmentFallback(KeyManagementOptions options, ILoggerFactory loggers)
    {
        if (options.XmlRepository is null || options.XmlEncryptor is null)
        {
            return;
        }

        var repository = new FallbackXmlRepository(options.XmlRepository, loggers.CreateLogger("AIAnimalFind.Web.DataProtection"));
        options.XmlEncryptor = new FallbackXmlEncryptor(options.XmlEncryptor, repository);
        options.XmlRepository = repository;
    }
}
