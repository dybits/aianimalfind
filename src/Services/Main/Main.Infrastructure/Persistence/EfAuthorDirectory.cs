using Main.Application.Abstractions;
using Main.Domain.Authors;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

internal sealed class EfAuthorDirectory(MainDbContext db) : IAuthorDirectory
{
    public async Task UpsertAsync(Guid userId, string email, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // Tracked on purpose: the refresh below is written by the unit of work's save. The per-user application lock serialises the
        // first writes of one user, so two requests cannot both insert the same author.
        var author = await db.Authors.FirstOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);
        if (author is null)
        {
            db.Authors.Add(Author.Create(userId, email, now));
            return;
        }

        author.Refresh(email, now);
    }

    public async Task<AuthorPreferences> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var row = await db.Authors
            .AsNoTracking()
            .Where(author => author.UserId == userId)
            .Select(author => new { author.ErasedAt, author.AiMatchEmails })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null ? AuthorPreferences.Default : new AuthorPreferences(true, row.ErasedAt is not null, row.AiMatchEmails);
    }

    public async Task SetAiMatchEmailsAsync(Guid userId, string email, bool emailVerified, bool enabled, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var author = await db.Authors.FirstOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);
        if (author is null)
        {
            author = Author.Create(userId, email, now);
            author.Refresh(email, emailVerified, now);
            db.Authors.Add(author);
        }
        else
        {
            author.Refresh(email, emailVerified, now);
        }

        author.SetAiMatchEmails(enabled, now);
    }

    public async Task<bool> SyncEmailVerifiedAsync(Guid userId, bool emailVerified, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Authors
            .Where(author => author.UserId == userId && author.ErasedAt == null && author.EmailVerified != emailVerified)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(author => author.EmailVerified, emailVerified).SetProperty(author => author.UpdatedAt, now),
                cancellationToken) > 0 && emailVerified;
}
