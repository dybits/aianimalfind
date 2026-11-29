using Microsoft.Data.SqlClient;

namespace AIAnimalFind.Migrator.Connection;

/// <summary>What a SQL Server error means for the migrator.</summary>
internal enum SqlErrorKind
{
    /// <summary>Anything else: not retried, not rewritten.</summary>
    Other,

    /// <summary>The database is paused or resuming (serverless auto-pause) or the call timed out: wait and retry.</summary>
    Waking,

    /// <summary>The identity may not do this: stop at once, no other credential is tried.</summary>
    PermissionDenied,

    /// <summary>The client IP is not allowed by the server firewall: stop at once.</summary>
    Firewall,
}

/// <summary>Maps SQL error numbers to <see cref="SqlErrorKind"/> and the fixed messages the pipeline shows.</summary>
internal static class SqlErrorMap
{
    /// <summary>The ADO.NET number of a timeout.</summary>
    public const int TimeoutNumber = -2;

    private static readonly HashSet<int> _permission = [18456, 229, 262, 297, 300, 916];
    private static readonly HashSet<int> _waking = [40613, 40197, 40501, 49918, 49919, 49920, 4060, 10928, 10929];

    public static SqlErrorKind Classify(int number)
    {
        if (number == 40615)
        {
            return SqlErrorKind.Firewall;
        }

        if (_permission.Contains(number))
        {
            return SqlErrorKind.PermissionDenied;
        }

        return number == TimeoutNumber || _waking.Contains(number) ? SqlErrorKind.Waking : SqlErrorKind.Other;
    }

    /// <summary>Classifies an exception: a <see cref="SqlException"/> by every error it carries, a <see cref="TimeoutException"/> as waking.</summary>
    public static SqlErrorKind Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql)
            {
                var kinds = sql.Errors.Cast<SqlError>().Select(e => Classify(e.Number)).Append(Classify(sql.Number)).ToList();
                foreach (var priority in new[] { SqlErrorKind.Firewall, SqlErrorKind.PermissionDenied, SqlErrorKind.Waking })
                {
                    if (kinds.Contains(priority))
                    {
                        return priority;
                    }
                }
            }
            else if (current is TimeoutException)
            {
                return SqlErrorKind.Waking;
            }
        }

        return SqlErrorKind.Other;
    }

    /// <summary>The SQL error number of the first <see cref="SqlException"/> in the chain, for the run record.</summary>
    public static int? NumberOf(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql)
            {
                return sql.Number;
            }
        }

        return null;
    }

    /// <summary>
    /// Text that is safe for the log, the run record and the summary: the message of our own failures, otherwise only the SQL error number or the exception
    /// type. The message of a SQL or framework exception is never used (SQL Server messages can contain data values, for example a duplicate key value).
    /// </summary>
    public static string SafeText(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is Model.MigratorFailure failure)
        {
            return failure.Message;
        }

        var number = NumberOf(exception);
        return number is null ? $"unexpected {exception.GetType().Name}" : $"SQL error {number}";
    }

    public static string PermissionMessage(string database) => $"permission denied for {database}";

    public static string FirewallMessage(string database) =>
        $"the SQL server firewall refused the connection to {database} (error 40615); the agent address is not allowed";
}
