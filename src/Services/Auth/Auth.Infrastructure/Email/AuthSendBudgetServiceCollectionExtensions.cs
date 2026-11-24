using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Auth.Infrastructure.Email;

/// <summary>Registers the persisted send budget of Auth (FEAT-018, SEC-013-04).</summary>
internal static class AuthSendBudgetServiceCollectionExtensions
{
    /// <summary>Adds the send-log store (scoped) and the restore gate (singleton). Nothing connects to a database here; the restore runs on the first send.</summary>
    internal static IServiceCollection AddAuthSendBudget(this IServiceCollection services)
    {
        services.TryAddScoped<IEmailSendLog, EfEmailSendLog>();
        services.TryAddSingleton<IAuthSendBudget, AuthSendBudget>();
        return services;
    }
}
