using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Persistence;

/// <summary>
/// Fails application start when the Auth database connection string is missing.
/// The failure message names the configuration key only, never a value.
/// </summary>
public sealed class AuthDatabaseOptionsValidator : IValidateOptions<AuthDatabaseOptions>
{
    private const string MissingMessage =
        "Missing required configuration '" + AuthDatabaseOptions.ConnectionStringKey + "'. " +
        "Set it with: dotnet user-secrets set \"" + AuthDatabaseOptions.ConnectionStringKey + "\" \"<value>\" " +
        "--project src/Services/Auth/Auth.Api";

    public ValidateOptionsResult Validate(string? name, AuthDatabaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return string.IsNullOrWhiteSpace(options.ConnectionString)
            ? ValidateOptionsResult.Fail(MissingMessage)
            : ValidateOptionsResult.Success;
    }
}
