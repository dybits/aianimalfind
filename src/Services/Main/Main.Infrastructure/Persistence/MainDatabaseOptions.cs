using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// Database settings of the Main service. The connection string is bound from <c>ConnectionStrings:MainDb</c>. It holds no secret:
/// Main signs in to Azure SQL with Microsoft Entra (the developer's <c>az login</c> locally, the managed identity when hosted),
/// and <see cref="MainConnectionStringValidator"/> rejects anything that carries a credential (ADR-0012 section 5).
/// </summary>
public sealed class MainDatabaseOptions
{
    /// <summary>The configuration key (under <c>ConnectionStrings</c>) that holds the connection string.</summary>
    public const string ConnectionStringName = "MainDb";

    /// <summary>The full configuration path of the connection string, used in error messages.</summary>
    public const string ConnectionStringKey = "ConnectionStrings:" + ConnectionStringName;

    /// <summary>The Main database connection string without any credential. Never log it.</summary>
    public string? ConnectionString { get; set; }
}

/// <summary>
/// Fails application start when the Main connection string is missing, malformed or carries a credential. The failure message names
/// the configuration key only, never a value or a part of one.
/// </summary>
public sealed class MainConnectionStringValidator : IValidateOptions<MainDatabaseOptions>
{
    public ValidateOptionsResult Validate(string? name, MainDatabaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var key = MainDatabaseOptions.ConnectionStringKey;
        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return ValidateOptionsResult.Fail($"Missing required configuration '{key}'. See README \"Running Main locally\".");
        }

        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(options.ConnectionString);
        }
        catch (ArgumentException)
        {
            return ValidateOptionsResult.Fail($"Configuration '{key}' is not a valid connection string.");
        }
        catch (FormatException)
        {
            return ValidateOptionsResult.Fail($"Configuration '{key}' is not a valid connection string.");
        }

        if (builder.ContainsKey("Password") && !string.IsNullOrEmpty(builder.Password))
        {
            return ValidateOptionsResult.Fail($"Configuration '{key}' must not contain a password: Main signs in with Microsoft Entra only.");
        }

        if (!string.IsNullOrEmpty(builder.UserID))
        {
            return ValidateOptionsResult.Fail($"Configuration '{key}' must not contain a user id: Main signs in with Microsoft Entra only.");
        }

        if (builder.IntegratedSecurity)
        {
            return ValidateOptionsResult.Fail($"Configuration '{key}' must not use integrated security: Main signs in with Microsoft Entra only.");
        }

        if (builder.Authentication is not (SqlAuthenticationMethod.ActiveDirectoryDefault or SqlAuthenticationMethod.ActiveDirectoryManagedIdentity))
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{key}' must set Authentication to 'Active Directory Default' or 'Active Directory Managed Identity'.");
        }

        if (builder.Encrypt == SqlConnectionEncryptOption.Optional)
        {
            return ValidateOptionsResult.Fail($"Configuration '{key}' must not turn encryption off.");
        }

        return ValidateOptionsResult.Success;
    }
}
