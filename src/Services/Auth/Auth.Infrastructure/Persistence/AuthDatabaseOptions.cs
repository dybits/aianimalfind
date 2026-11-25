namespace Auth.Infrastructure.Persistence;

/// <summary>
/// Database settings of the Auth service. The connection string is bound from <c>ConnectionStrings:AuthDb</c>.
/// </summary>
public sealed class AuthDatabaseOptions
{
    /// <summary>The configuration key (under <c>ConnectionStrings</c>) that holds the connection string.</summary>
    public const string ConnectionStringName = "AuthDb";

    /// <summary>The full configuration path of the connection string, used in error messages.</summary>
    public const string ConnectionStringKey = "ConnectionStrings:" + ConnectionStringName;

    /// <summary>
    /// Development-only, non-secret override (ADR-0032): a LocalDB connection string without credentials that replaces the vault value when the app runs in Development.
    /// It must not exist in any other environment.
    /// </summary>
    public const string DevelopmentOverrideKey = "Database:DevelopmentConnectionString";

    /// <summary>The Auth database connection string. Secret — Azure Key Vault (<c>ConnectionStrings--AuthDb</c>). Never log it.</summary>
    public string? ConnectionString { get; set; }
}
