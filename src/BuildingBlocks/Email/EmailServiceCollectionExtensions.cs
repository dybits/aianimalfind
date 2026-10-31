using Azure.Communication.Email;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Email;

/// <summary>Registers the e-mail building block in a service (ADR-0023).</summary>
public static class EmailServiceCollectionExtensions
{
    /// <summary>The retries of a failed ACS call before it is reported (the SDK's exponential back-off).</summary>
    internal const int MaxRetries = 2;

    /// <summary>The time a single network call to ACS may take.</summary>
    internal static readonly TimeSpan NetworkTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Adds <see cref="EmailSenderOptions"/> (section <c>Email</c>, validated on start; <c>Pickup</c> is refused outside Development) and
    /// <see cref="IEmailSender"/>: <see cref="AcsEmailSender"/> or <see cref="PickupDirectoryEmailSender"/>, chosen by <c>Email:Provider</c>.
    /// Nothing connects to Azure here. With <c>Pickup</c> the <paramref name="credential"/> is never used.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The host configuration (no secret is read from it).</param>
    /// <param name="credential">The Entra credential of the service (ADR-0008 chain); used only by the ACS sender.</param>
    /// <param name="environment">The host environment; decides where <c>Pickup</c> and a plain-http web address are allowed.</param>
    public static IServiceCollection AddEmailSender(
        this IServiceCollection services,
        IConfiguration configuration,
        TokenCredential credential,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddOptions<EmailSenderOptions>()
            .Bind(configuration.GetSection(EmailSenderOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<EmailSenderOptions>, EmailSenderOptionsValidator>(_ => new EmailSenderOptionsValidator(environment)));

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IEmailSender>(provider => CreateSender(
            provider.GetRequiredService<IOptions<EmailSenderOptions>>().Value,
            credential,
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILoggerFactory>()));

        return services;
    }

    /// <summary>
    /// Adds the send budget of the service (<see cref="EmailSendBudgetOptions"/>, section <c>Email</c>, validated on start) and the
    /// <see cref="EmailSendThrottle"/> that enforces it (one per process).
    /// </summary>
    public static IServiceCollection AddEmailSendBudget(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<EmailSendBudgetOptions>()
            .Bind(configuration.GetSection(EmailSendBudgetOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<EmailSendBudgetOptions>, EmailSendBudgetOptionsValidator>());
        services.TryAddSingleton<EmailSendThrottle>();

        return services;
    }

    /// <summary>Builds the sender for validated <paramref name="options"/>. Creating the ACS client does not connect or sign in.</summary>
    internal static IEmailSender CreateSender(EmailSenderOptions options, TokenCredential credential, TimeProvider time, ILoggerFactory loggers)
    {
        switch (options.ParsedProvider)
        {
            case EmailProvider.Pickup:
                return new PickupDirectoryEmailSender(Options.Create(options), time, loggers.CreateLogger<PickupDirectoryEmailSender>());

            case EmailProvider.Acs:
                var client = new EmailClient(new Uri(options.AcsEndpoint!.Trim(), UriKind.Absolute), credential, ClientOptions());
                var codes = options.PermanentFailureCodes is { Length: > 0 } configured
                    ? new HashSet<string>(configured, StringComparer.OrdinalIgnoreCase)
                    : null;
                return new AcsEmailSender(
                    new AcsEmailClientAdapter(client, options.SenderAddress!.Trim()),
                    time,
                    loggers.CreateLogger<AcsEmailSender>(),
                    codes);

            default:
                throw new InvalidOperationException($"{EmailSenderOptions.ProviderKey} is not valid.");
        }
    }

    /// <summary>Bounded retries and timeout, and no content in the SDK's own logging, so a provider outage fails fast and no address reaches a log.</summary>
    internal static EmailClientOptions ClientOptions()
    {
        var options = new EmailClientOptions();
        options.Retry.Mode = RetryMode.Exponential;
        options.Retry.MaxRetries = MaxRetries;
        options.Retry.NetworkTimeout = NetworkTimeout;
        options.Diagnostics.IsLoggingContentEnabled = false;
        return options;
    }
}
