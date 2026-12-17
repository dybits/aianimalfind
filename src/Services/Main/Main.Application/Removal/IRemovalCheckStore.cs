namespace Main.Application.Removal;

/// <summary>
/// The three read-only questions of the removal check (FEAT-040, ADR-0043), a Main-owned port so the handler is unit-testable without a
/// database. Every method only reads, inside the open unit of work.
/// </summary>
public interface IRemovalCheckStore
{
    /// <summary>Whether the user has a listing of any status, soft-deleted and not yet purged ones included.</summary>
    Task<bool> HasListingAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Whether the user is the requester or the author of any contact request.</summary>
    Task<bool> HasContactRequestAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Whether Main's author row of the user says that the e-mail address is verified.</summary>
    Task<bool> IsVerifiedInMainAsync(Guid userId, CancellationToken cancellationToken);
}
