using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence;

/// <summary>
/// Recognises the database error of a violated unique index. Port that lets the registration handler turn a lost race
/// (two requests with the same email) into a <c>409</c> and lets tests exercise that path without a real database.
/// </summary>
public interface IUniqueConstraintDetector
{
    /// <summary>True when the exception was caused by a unique index or unique constraint violation.</summary>
    bool IsUniqueViolation(DbUpdateException exception);
}
