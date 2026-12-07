using AiAnalysis.Application.Chain;
using AiAnalysis.Application.Guards;
using AiAnalysis.Application.Maintenance;
using AiAnalysis.Application.Matching;
using AiAnalysis.Application.Observability;
using AiAnalysis.Application.Projection;
using AiAnalysis.Application.Reconcile;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Application;

/// <summary>Registers the use cases of the AI service. The ports they need are registered by the infrastructure layer.</summary>
public static class DependencyInjection
{
    public static IServiceCollection AddAiApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AiOptions>, AiOptionsValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MatchingOptions>, MatchingOptionsValidator>());

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<AiMetrics>();
        services.AddSingleton<AiAvailability>();

        services.AddSingleton<ScoringStamp>();
        services.AddScoped<UsageGuard>();
        services.AddScoped<MatchingRunner>();
        services.AddScoped<ResultProjector>();
        services.AddScoped<AnalysisChainRunner>();
        services.AddScoped<ListingEraser>();
        services.AddScoped<ErasureGuard>();
        services.AddScoped<ReconcileListingHandler>();
        services.AddScoped<MatchRescoreSweep>();
        services.AddScoped<DailyMaintenanceHandler>();

        return services;
    }
}
