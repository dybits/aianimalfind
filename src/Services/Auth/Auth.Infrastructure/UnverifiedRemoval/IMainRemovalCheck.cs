namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>What Main said about one account (FEAT-040, ADR-0043).</summary>
public enum RemovalAnswerKind
{
    /// <summary>Main clearly says it holds nothing that protects the account: HTTP 200, <c>keep</c> is the JSON <c>false</c> and the reason is <c>None</c>.</summary>
    Unused = 0,

    /// <summary>Main clearly says to keep the account, with a known reason.</summary>
    Keep = 1,

    /// <summary>Anything else: no answer, an error, a wrong status, an odd body. It always means keep.</summary>
    Unclear = 2,
}

/// <summary>The reason Main gives for keeping an account.</summary>
public enum RemovalKeepReason
{
    /// <summary>No reason (the answer was not "keep").</summary>
    None = 0,

    /// <summary>A listing of any status.</summary>
    Listing = 1,

    /// <summary>A contact request, sent or received.</summary>
    ContactRequest = 2,

    /// <summary>Main already holds the address as verified.</summary>
    VerifiedInMain = 3,
}

/// <summary>The answer of the removal check. Only <see cref="RemovalAnswerKind.Unused"/> lets the removal go on.</summary>
/// <param name="Kind">What Main said.</param>
/// <param name="Reason">The reason, for <see cref="RemovalAnswerKind.Keep"/> only.</param>
public sealed record RemovalCheckAnswer(RemovalAnswerKind Kind, RemovalKeepReason Reason = RemovalKeepReason.None)
{
    /// <summary>A clear "unused".</summary>
    public static RemovalCheckAnswer Unused { get; } = new(RemovalAnswerKind.Unused);

    /// <summary>No clear answer: keep.</summary>
    public static RemovalCheckAnswer Unclear { get; } = new(RemovalAnswerKind.Unclear);

    /// <summary>A clear "keep" with a reason.</summary>
    public static RemovalCheckAnswer Keep(RemovalKeepReason reason) => new(RemovalAnswerKind.Keep, reason);
}

/// <summary>The read-only question to Main: does it hold anything that protects this account?</summary>
public interface IMainRemovalCheck
{
    /// <summary>One bounded call. Every problem is <see cref="RemovalAnswerKind.Unclear"/>; only the caller's cancellation throws.</summary>
    Task<RemovalCheckAnswer> CheckAsync(Guid userId, CancellationToken cancellationToken);
}
