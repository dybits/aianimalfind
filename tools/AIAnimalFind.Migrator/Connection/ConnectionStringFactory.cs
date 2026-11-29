using System.Data.Common;
using System.Text.RegularExpressions;
using AIAnimalFind.Migrator.Model;

namespace AIAnimalFind.Migrator.Connection;

/// <summary>
/// Builds the credential-free connection string of a database (ADR-0036). The server name comes from the validated name suffix and the database from
/// the fixed set; the token is added in memory by <c>DatabaseConnector</c>, so the string itself never holds a secret and is still never logged.
/// </summary>
internal static partial class ConnectionStringFactory
{
    private static readonly HashSet<string> _credentialKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "password",
        "pwd",
        "userid",
        "uid",
        "authentication",
        "integratedsecurity",
        "trustedconnection",
        "accesstoken",
    };

    public static string Create(string environment, string nameSuffix, string database)
    {
        if (!EnvironmentName().IsMatch(environment ?? string.Empty))
        {
            throw new MigratorFailure("environment name is invalid");
        }

        if (!NameSuffix().IsMatch(nameSuffix ?? string.Empty))
        {
            throw new MigratorFailure("name suffix is invalid (expected three letters and up to two digits)");
        }

        if (!DatabaseNames.All.Contains(database, StringComparer.Ordinal))
        {
            throw new MigratorFailure("database must be one of auth, main, ai");
        }

        var connectionString =
            $"Server=tcp:sql-aianimalfind-{environment}-{nameSuffix}.database.windows.net,1433;Database={database};Encrypt=True;Connect Timeout=60";
        Validate(connectionString);
        return connectionString;
    }

    /// <summary>Throws when the string carries a credential or an authentication mode: the tool signs in with its Entra token only.</summary>
    public static void Validate(string connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionString);

        DbConnectionStringBuilder builder;
        try
        {
            builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
        }
        catch (ArgumentException ex)
        {
            throw new MigratorFailure("connection string is not valid", ex);
        }

        foreach (string key in builder.Keys)
        {
            if (_credentialKeywords.Contains(key.Replace(" ", string.Empty, StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal)))
            {
                throw new MigratorFailure("connection string must not contain a credential or an authentication keyword");
            }
        }
    }

    [GeneratedRegex("^[a-z]{3,8}$")]
    private static partial Regex EnvironmentName();

    [GeneratedRegex("^[a-z]{3}[0-9]{0,2}$")]
    private static partial Regex NameSuffix();
}
