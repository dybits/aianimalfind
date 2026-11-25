using Auth.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace Auth.Api.Hosting;

/// <summary>
/// Development-only database override (ADR-0032). The vault still holds <c>ConnectionStrings:AuthDb</c> in its hosted Managed Identity form. When the
/// app runs in Development and <c>Database:DevelopmentConnectionString</c> is set (a LocalDB string without credentials, in
/// <c>appsettings.Development.json</c>), that value replaces it in <see cref="AuthDatabaseOptions"/>. Outside Development the override is never
/// applied and the key must not exist at all (<see cref="HostedConfigurationGuard"/>). It is not a secret, so it is not in the vault allow-list.
/// </summary>
internal static partial class DevelopmentDatabaseOverride
{
    internal const string LogCategory = "Auth.Api.Hosting.DevelopmentDatabaseOverride";

    /// <summary>The trimmed override value, or <c>null</c> when the key is absent or blank.</summary>
    public static string? Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var value = configuration[AuthDatabaseOptions.DevelopmentOverrideKey]?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>The override must be a valid connection string without a user id or a password. The message names the key only, never the value.</summary>
    public static void EnsureCredentialFree(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var key = AuthDatabaseOptions.DevelopmentOverrideKey;
        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(value);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            throw new StartupConfigurationException($"{key} is not a valid connection string.");
        }

        if (!string.IsNullOrEmpty(builder.UserID) || !string.IsNullOrEmpty(builder.Password))
        {
            throw new StartupConfigurationException($"{key} must not contain a user id or a password.");
        }
    }

    /// <summary>In Development, with a value: the value replaces the connection string of <see cref="AuthDatabaseOptions"/>. Otherwise nothing changes.</summary>
    public static IServiceCollection AddDevelopmentDatabaseOverride(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        if (!environment.IsDevelopment())
        {
            return services;
        }

        var value = Read(configuration);
        if (value is null)
        {
            return services;
        }

        EnsureCredentialFree(value);
        services.PostConfigure<AuthDatabaseOptions>(options => options.ConnectionString = value);
        services.AddSingleton<DevelopmentDatabaseOverrideMarker>();
        return services;
    }

    /// <summary>Logs event 2202 when the override is active: the key name only, never the value.</summary>
    public static void LogDevelopmentDatabaseOverride(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (app.Services.GetService<DevelopmentDatabaseOverrideMarker>() is null)
        {
            return;
        }

        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory);
        LogActive(logger, AuthDatabaseOptions.DevelopmentOverrideKey);
    }

    [LoggerMessage(EventId = 2202, EventName = "DevelopmentDatabaseOverrideActive", Level = LogLevel.Information, Message = "Development only: the Auth database connection comes from {ConfigurationKey} instead of the Key Vault value.")]
    internal static partial void LogActive(ILogger logger, string configurationKey);
}

/// <summary>Registered only when the override is applied.</summary>
internal sealed class DevelopmentDatabaseOverrideMarker;
