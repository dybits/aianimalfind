using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;
using SessionOptions = AIAnimalFind.Web.Auth.SessionOptions;

namespace AIAnimalFind.Web.Hosting;

/// <summary>Composition of the Web host (design section 2.2). <c>Program.cs</c> only calls these methods.</summary>
internal static class WebHostingExtensions
{
    /// <summary>The largest request body Web accepts: forms plus the antiforgery token.</summary>
    internal const long MaxRequestBodyBytes = 32 * 1024;

    public static void ConfigureLogging(this ILoggingBuilder logging)
    {
        ArgumentNullException.ThrowIfNull(logging);

        logging.ClearProviders();
        logging.AddJsonConsole(options =>
        {
            options.IncludeScopes = true;
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
        });
    }

    public static void ConfigureKestrel(KestrelServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.AddServerHeader = false;
        options.Limits.MaxRequestBodySize = MaxRequestBodyBytes;
    }

    public static IServiceCollection AddWeb(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton(TimeProvider.System);
        services.AddRazorComponents();

        services.AddOptions<AuthApiOptions>()
            .Bind(configuration.GetSection(AuthApiOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AuthApiOptions>, AuthApiOptionsValidator>();

        services.AddOptions<SessionOptions>()
            .Bind(configuration.GetSection(SessionOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<SessionOptions>, SessionOptionsValidator>();

        services.AddDataProtection().SetApplicationName("AIAnimalFind.Web");

        return services;
    }

    /// <summary>
    /// Validates the options now, before the host runs, so a configuration mistake ends the start with the value-free line
    /// and exit code 1 (the options are otherwise only validated when the host starts).
    /// </summary>
    public static void EnsureOptionsAreValid(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _ = services.GetRequiredService<IOptions<AuthApiOptions>>().Value;
        _ = services.GetRequiredService<IOptions<SessionOptions>>().Value;
    }

    public static WebApplication UseWeb(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapStaticAssets();
        app.MapRazorComponents<App>();

        return app;
    }
}
