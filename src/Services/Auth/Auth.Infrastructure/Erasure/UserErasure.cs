namespace Auth.Infrastructure.Erasure;

/// <summary>Why the last attempt to tell Main about an erased account failed. Stored as a tinyint; no text, no personal data.</summary>
public enum DeliveryFailureKind : byte
{
    /// <summary>The call ran into <c>Erasure:MainCallTimeout</c>.</summary>
    Timeout = 1,

    /// <summary>Main could not be reached (connection refused, DNS, TLS).</summary>
    Unreachable = 2,

    /// <summary>Main answered with an unexpected HTTP status (5xx, 409 <c>try-again</c>, an unreadable body).</summary>
    HttpStatus = 3,

    /// <summary>Main refused the service token (401 or 403): a configuration error that an operator must fix.</summary>
    Refused = 4,
}

/// <summary>Why the account was erased (FEAT-040). Stored as a tinyint; says nothing about the person.</summary>
public enum ErasureOrigin : byte
{
    /// <summary>The person deleted the account ("Delete my account").</summary>
    ByPerson = 0,

    /// <summary>The e-mail address was never verified within the period (ADR-0043).</summary>
    Unverified = 1,
}

/// <summary>
/// The durable record of one account erasure (FEAT-010, ADR-0021). It is written in the same transaction that deletes the user
/// and it outlives the user: the primary key is the former user id, <b>deliberately without a foreign key to <c>Users</c></b>.
/// It holds only the pseudonymous id and times (BR-5); never an email, a name or a Google subject. Main confirms the erasure
/// of its own data by setting <see cref="MainErasedAt"/>; until then the row is pending and the retrier repeats the call.
/// </summary>
public sealed class UserErasure
{
    /// <summary>The former <c>Users.Id</c>. Primary key, never generated.</summary>
    public Guid UserId { get; set; }

    /// <summary>When the account was deleted (the point of no return).</summary>
    public DateTimeOffset RequestedAt { get; set; }

    /// <summary>When Main confirmed its erasure. <see langword="null"/> while pending.</summary>
    public DateTimeOffset? MainErasedAt { get; set; }

    /// <summary>How many calls to Main failed so far.</summary>
    public int Attempts { get; set; }

    /// <summary>When the retrier tries again. <see langword="null"/> once Main confirmed.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>The kind of the last failure; <see langword="null"/> when no attempt failed yet.</summary>
    public DeliveryFailureKind? LastFailure { get; set; }

    /// <summary>Why the account is gone (FEAT-040): by the person or because its e-mail address was never verified.</summary>
    public ErasureOrigin Origin { get; set; }

    /// <summary>A new pending row: due immediately, because the inline call happens right after the commit.</summary>
    public static UserErasure Pending(Guid userId, DateTimeOffset now, ErasureOrigin origin = ErasureOrigin.ByPerson) => new()
    {
        UserId = userId,
        RequestedAt = now,
        NextAttemptAt = now,
        Origin = origin,
    };
}
