using FluentValidation;
using Main.Api.Features.Listings;
using Main.Api.Features.Matches;
using Main.Api.Features.Moderation;
using Main.Api.Features.MyListings;
using Main.Api.Features.Reports;
using Main.Application.Listings;
using Main.Application.Listings.Close;
using Main.Application.Listings.Contact;
using Main.Application.Listings.Create;
using Main.Application.Listings.Delete;
using Main.Application.Listings.Details;
using Main.Application.Listings.Edit;
using Main.Application.Listings.Mine;
using Main.Application.Listings.Photos;
using Main.Application.Listings.Reopen;
using Main.Application.Listings.Search;
using Main.Application.Moderation;
using Main.Application.Reports;
using Main.Infrastructure;
using Main.Infrastructure.Auth;
using Main.Infrastructure.Persistence;
using Main.Infrastructure.Storage;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;

namespace Main.Api.Hosting;

/// <summary>Composition of the Main API: service registration, the middleware pipeline and the start-up checks. <c>Program</c> only calls these.</summary>
internal static class MainApiHostingExtensions
{
    public static IServiceCollection AddMainApi(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddMainInfrastructure(configuration);
        services.AddMainJson();
        services.AddMainProblemDetails();
        services.AddMainHealthChecks();
        services.AddMainOpenApi();
        services.AddMainJwtAuthentication();
        services.AddMainRateLimiting(configuration);
        services.AddMainForwardedHeaders(configuration);
        services.AddMainHandlers();

        return services;
    }

    /// <summary>
    /// Kestrel limits: no <c>Server</c> header and a 64 KB request body limit on every endpoint. The upload endpoints raise it for their
    /// own request only (<see cref="RequestBodyLimitMiddleware"/>), which also covers bodies sent without a <c>Content-Length</c>.
    /// </summary>
    public static void ConfigureKestrel(KestrelServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.AddServerHeader = false;
        options.Limits.MaxRequestBodySize = RequestBodyLimitMiddleware.DefaultMaxBodyBytes;
    }

    /// <summary>
    /// The middleware order: forwarded headers first (so HSTS, HTTPS redirection and the rate limiter see the real scheme and client
    /// IP), then security headers, error handling, status pages, the body limit, authentication, the rate limiter and authorization.
    /// Authentication runs before the rate limiter so that owner writes are limited per caller (<c>sub</c>) instead of per IP;
    /// authorization stays after the limiter, so denied calls are throttled too.
    /// </summary>
    public static WebApplication UseMainApi(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        ForwardedHeadersSetup.WarnIfNoTrustedProxy(
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Main.Api.ForwardedHeaders"),
            app.Environment,
            app.Configuration);

        app.UseForwardedHeaders();
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseExceptionHandler();

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
            app.UseHttpsRedirection();
        }

        app.UseStatusCodePages();
        app.UseMiddleware<RequestBodyLimitMiddleware>(false);
        app.UseAuthentication();
        app.UseMiddleware<RequestBodyLimitMiddleware>(true);
        app.UseRateLimiter();
        app.UseAuthorization();

        return app;
    }

    /// <summary>Maps every Main API endpoint.</summary>
    public static IEndpointRouteBuilder MapMainEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapListings();
        endpoints.MapMatches();
        endpoints.MapMyListings();
        endpoints.MapReports();
        endpoints.MapModeration();

        return endpoints;
    }

    /// <summary>
    /// Validates the options now, before the host runs, so a configuration mistake ends the start with the value-free line and exit
    /// code 1 (the options are otherwise only validated when the host starts, after the migrations). Nothing here touches the database,
    /// Blob Storage or Auth.
    /// </summary>
    public static void EnsureOptionsAreValid(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _ = services.GetRequiredService<IOptions<MainDatabaseOptions>>().Value;
        _ = services.GetRequiredService<IOptions<StorageOptions>>().Value;
        _ = services.GetRequiredService<IOptions<AuthApiOptions>>().Value;
        _ = services.GetRequiredService<IOptions<MainJwtOptions>>().Value;
        _ = services.GetRequiredService<IOptions<ListingsOptions>>().Value;
        _ = services.GetRequiredService<IOptions<Main.Application.Listings.ChipMatching.ChipMatchingOptions>>().Value;
        _ = services.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
    }

    private static IServiceCollection AddMainHandlers(this IServiceCollection services)
    {
        services.AddValidatorsFromAssemblyContaining<CreateListingValidator>(includeInternalTypes: true);

        services.AddScoped<Main.Application.Listings.ChipMatching.ChipMatchStep>();
        services.AddScoped<Main.Application.Listings.ChipMatching.ChipFanOut>();
        services.AddScoped<Main.Application.Listings.Matches.GetChipMatchesHandler>();
        services.AddScoped<Main.Application.Listings.Matches.GetListingMatchesHandler>();
        services.AddScoped<Main.Application.Listings.Matches.DismissMatchHandler>();
        services.AddScoped<Main.Application.Listings.Matches.GetStaffMatchesHandler>();
        services.AddScoped<Main.Application.Listings.Matches.UndoDismissalHandler>();
        services.AddScoped<CreateListingHandler>();
        services.AddScoped<GetListingHandler>();
        services.AddScoped<GetPhotoHandler>();
        services.AddScoped<GetMyListingsHandler>();
        services.AddScoped<SearchListingsHandler>();
        services.AddScoped<GetContactHandler>();
        services.AddScoped<EditListingHandler>();
        services.AddScoped<CloseListingHandler>();
        services.AddScoped<ReopenListingHandler>();
        services.AddScoped<DeleteListingHandler>();
        services.AddScoped<ReportListingHandler>();
        services.AddScoped<GetModerationQueueHandler>();
        services.AddScoped<GetStaffListingHandler>();
        services.AddScoped<ModerationActionRunner>();
        services.AddScoped<RemoveListingHandler>();
        services.AddScoped<RestoreListingHandler>();
        services.AddScoped<DismissReportsHandler>();

        return services;
    }
}
