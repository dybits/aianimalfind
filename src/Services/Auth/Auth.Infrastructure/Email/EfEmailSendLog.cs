using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Email;

/// <summary>EF Core implementation of <see cref="IEmailSendLog"/>. The SQL is verified by the manual session (M5).</summary>
internal sealed class EfEmailSendLog(AuthDbContext db) : IEmailSendLog
{
    private static readonly TimeSpan _window = TimeSpan.FromHours(1);

    public async Task<IReadOnlyList<DateTimeOffset>> LoadRecentAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now - _window;
        return await db.EmailSendLog
            .AsNoTracking()
            .Where(entry => entry.SentAt > since)
            .OrderBy(entry => entry.SentAt)
            .Select(entry => entry.SentAt)
            .ToListAsync(cancellationToken);
    }

    public async Task RecordAsync(DateTimeOffset sentAt, CancellationToken cancellationToken)
    {
        var before = sentAt - _window;
        await db.EmailSendLog.Where(entry => entry.SentAt <= before).ExecuteDeleteAsync(cancellationToken);

        db.EmailSendLog.Add(new EmailSendLogEntry { SentAt = sentAt });
        await db.SaveChangesAsync(cancellationToken);
    }
}
