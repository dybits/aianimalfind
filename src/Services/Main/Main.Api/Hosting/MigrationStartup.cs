using Main.Infrastructure.Persistence;

namespace Main.Api.Hosting;

/// <summary>Runs the migration step of the start-up sequence.</summary>
internal static class MigrationStartup
{
    /// <summary>
    /// Applies pending migrations when <c>Database:ApplyMigrationsOnStartup</c> is true. It is false in every environment by default
    /// (plan D2): a start of Main must not wake the serverless database; migrations are applied with <c>dotnet ef database update</c>.
    /// </summary>
    public static async Task ApplyMigrationsIfEnabledAsync(this WebApplication app, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(app);

        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<MigrationRunner>().RunAsync(cancellationToken);
    }
}
