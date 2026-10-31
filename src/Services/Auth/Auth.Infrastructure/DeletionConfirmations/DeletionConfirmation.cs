namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>
/// The purpose-bound record that lets Auth send one "your account was deleted" e-mail after the erasure completed (FEAT-012, ADR-0024).
/// It holds the only copy of the address, taken <b>inside the deletion transaction</b> and only when the e-mail was confirmed, and it is
/// hard-deleted as soon as its purpose ends: the mail was accepted, the provider rejected the address for good, or <see cref="DeleteBy"/>
/// passed. There is no failed or kept state; the pseudonymous failure record is the log line. The key is the former user id, the same id
/// as the erasure row (<c>UserErasures</c>, which is permanent and never holds an address).
/// </summary>
internal sealed class DeletionConfirmation
{
    /// <summary>The longest stored address (the ASP.NET Core Identity limit).</summary>
    public const int MaxEmailLength = 256;

    /// <summary>The longest stored provider failure code.</summary>
    public const int MaxFailureLength = 64;

    /// <summary>The most time a row may live after the erasure completed. Enforced by a check constraint, not only by code.</summary>
    public static readonly TimeSpan MaxLifeAfterCompletion = TimeSpan.FromHours(24);

    /// <summary>The former <c>Users.Id</c> = <c>UserErasures.UserId</c>. Primary key, never generated.</summary>
    public Guid UserId { get; set; }

    /// <summary>The confirmed address the mail goes to. Personal data; never log it. The only copy.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>The provider operation id (ACS) or the file name (Pickup): the same for every attempt of this row.</summary>
    public Guid MessageId { get; set; }

    /// <summary>When Main confirmed the erasure (the time shown in the mail). <see langword="null"/> while waiting for the erasure.</summary>
    public DateTimeOffset? ErasureCompletedAt { get; set; }

    /// <summary>When the next send attempt is due. <see langword="null"/> while waiting for the erasure.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>The hard stop: the row is deleted without a mail at this time. The request plus the wait for Main at first, then at most 24 hours after completion.</summary>
    public DateTimeOffset DeleteBy { get; set; }

    /// <summary>How many sends failed transiently so far (throttling does not count).</summary>
    public int Attempts { get; set; }

    /// <summary>The claim of a dispatcher; the row is hidden from others until this time. <see langword="null"/> when nobody holds it.</summary>
    public DateTimeOffset? LockedUntil { get; set; }

    /// <summary>The provider's failure code of the last attempt (never a message). <see langword="null"/> when no attempt failed.</summary>
    public string? LastFailure { get; set; }

    /// <summary>A new row that waits for the erasure to complete.</summary>
    public static DeletionConfirmation Waiting(Guid userId, string email, Guid messageId, DateTimeOffset deleteBy) => new()
    {
        UserId = userId,
        Email = email,
        MessageId = messageId,
        DeleteBy = deleteBy,
    };
}
