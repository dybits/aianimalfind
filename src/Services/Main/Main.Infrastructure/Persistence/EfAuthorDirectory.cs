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
}
