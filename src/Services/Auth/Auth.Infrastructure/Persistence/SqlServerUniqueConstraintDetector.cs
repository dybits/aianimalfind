using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence;

/// <summary>SQL Server: error 2601 (duplicate key in a unique index) or 2627 (unique/primary key constraint violation).</summary>
internal sealed class SqlServerUniqueConstraintDetector : IUniqueConstraintDetector
{
    private const int DuplicateKeyInUniqueIndex = 2601;
    private const int UniqueConstraintViolation = 2627;

    public bool IsUniqueViolation(DbUpdateException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception.InnerException is SqlException sql
            && sql.Errors.Cast<SqlError>().Any(error => error.Number is DuplicateKeyInUniqueIndex or UniqueConstraintViolation);
    }
}
