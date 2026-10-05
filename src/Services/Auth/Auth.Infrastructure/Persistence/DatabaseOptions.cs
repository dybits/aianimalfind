namespace Auth.Infrastructure.Persistence;

/// <summary>Database behaviour settings, bound from the <c>Database</c> configuration section.</summary>
public sealed class DatabaseOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Database";

    /// <summary>
    /// Apply pending EF Core migrations when the service starts. Only <c>appsettings.Development.json</c> sets this
    /// to <see langword="true"/>; hosted environments apply migrations from the pipeline.
    /// </summary>
    public bool ApplyMigrationsOnStartup { get; set; }
}
