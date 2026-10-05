using Auth.Infrastructure.Persistence;

namespace Auth.Api.Hosting;

/// <summary>Runs the migration step of the start-up sequence.</summary>
internal static class MigrationStartup
{
    /// <summary>
    /// Applies pending migrations when <c>Database:ApplyMigrationsOnStartup</c> is true (Development only).
    /// Hosted environments apply migrations from the deployment pipeline instead.
    /// </summary>
    public static async Task ApplyMigrationsIfEnabledAsync(this WebApplication app, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(app);

        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<MigrationRunner>().RunAsync(cancellationToken);
    }
}
