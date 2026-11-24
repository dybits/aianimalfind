using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.EmailVerification;

/// <summary>Registers e-mail verification (FEAT-013, ADR-0025).</summary>
public static class EmailVerificationServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="EmailVerificationOptions"/> (section <c>EmailVerification</c>, validated on start, non-secret, never from Key Vault), the store,
    /// the token generator and <see cref="IEmailVerificationService"/>. The e-mail sender and the send budget (<c>AddEmailSender</c>,
    /// <c>AddEmailSendBudget</c>) are registered by the API. Nothing connects to a database or a mail provider here.
    /// </summary>
    public static IServiceCollection AddEmailVerification(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<EmailVerificationOptions>()
            .Bind(configuration.GetSection(EmailVerificationOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<EmailVerificationOptions>, EmailVerificationOptionsValidator>());
        services.AddSingleton<IValidateOptions<EmailVerificationOptions>>(new EmailVerificationBudgetValidator(configuration));

        services.AddAuthSendBudget();
        services.TryAddSingleton<IDeletionConfirmationBacklog, DeletionConfirmationBacklog>();
        services.TryAddSingleton<IEmailVerificationTokenGenerator, EmailVerificationTokenGenerator>();
        services.TryAddScoped<IEmailVerificationStore, EfEmailVerificationStore>();
        services.TryAddScoped<IEmailVerificationService, EmailVerificationService>();

        return services;
    }
}
