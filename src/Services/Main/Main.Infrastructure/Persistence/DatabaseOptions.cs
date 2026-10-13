namespace Main.Infrastructure.Persistence;

/// <summary>Database behaviour settings, bound from the <c>Database</c> configuration section.</summary>
public sealed class DatabaseOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Database";

    /// <summary>
    /// Apply pending EF Core migrations when the service starts. Off by default and off in Development as well (plan D2): a start of
    /// Main must not wake the serverless database. Migrations are applied with <c>dotnet ef database update --connection</c>.
    /// </summary>
    public bool ApplyMigrationsOnStartup { get; set; }
}
