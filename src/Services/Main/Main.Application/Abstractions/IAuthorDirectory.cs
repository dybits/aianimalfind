namespace Main.Application.Abstractions;

/// <summary>Main's snapshot of the Auth accounts it needs: user id and email, taken from the access token on every write (ADR-0012).</summary>
public interface IAuthorDirectory
{
    /// <summary>Inserts the author or takes over the email of the latest token. Needs an open unit of work (it saves with it).</summary>
    Task UpsertAsync(Guid userId, string email, DateTimeOffset now, CancellationToken cancellationToken);
}
