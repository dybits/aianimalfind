using Main.Application.Email;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Main.Application.MatchEmails;

/// <summary>Registers the match-mail application services (FEAT-025). The ports are registered by the infrastructure.</summary>
public static class MatchEmailsRegistration
{
    /// <summary>Adds the options (validated on start), the planner state and the passes.</summary>
    public static IServiceCollection AddMatchEmails(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IValidateOptions<MatchEmailOptions>, MatchEmailOptionsValidator>();
        services.AddSingleton<MatchMailState>();
        services.AddScoped<NoticeDetector>();
        services.AddScoped<ChipNoticeSweep>();
        services.AddScoped<AiResultsNoticeScan>();
        services.AddScoped<NoticeQueuePass>();
        services.AddScoped<IMatchMailPass, MatchMailPass>();
        services.AddScoped<GetEmailPreferencesHandler>();
        services.AddScoped<SetEmailPreferencesHandler>();
        return services;
    }
}
