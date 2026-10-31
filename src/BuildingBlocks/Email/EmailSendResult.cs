namespace AIAnimalFind.Email;

/// <summary>What a send ended in.</summary>
public enum EmailSendOutcome
{
    /// <summary>The provider accepted the message.</summary>
    Sent = 0,

    /// <summary>The provider asked to slow down; try again after <see cref="EmailSendResult.RetryAfter"/>.</summary>
    Throttled = 1,

    /// <summary>A temporary failure; try again later with backoff.</summary>
    TransientFailure = 2,

    /// <summary>The message can never be sent (for example an invalid recipient); do not retry.</summary>
    PermanentFailure = 3,
}

/// <summary>
/// The result of <see cref="IEmailSender.SendAsync"/>. A failure carries a short code (a provider error code or a reason name,
/// never an address, a message text or a provider message), so it is safe to log and to store.
/// </summary>
public sealed record EmailSendResult
{
    /// <summary>The longest failure code.</summary>
    public const int MaxCodeLength = 64;

    private EmailSendResult(EmailSendOutcome outcome, TimeSpan? retryAfter, string? code)
    {
        Outcome = outcome;
        RetryAfter = retryAfter;
        Code = code;
    }

    /// <summary>What happened.</summary>
    public EmailSendOutcome Outcome { get; }

    /// <summary>For <see cref="EmailSendOutcome.Throttled"/>: how long to wait; otherwise <see langword="null"/>.</summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary>For a failure: a short code, at most <see cref="MaxCodeLength"/> characters; otherwise <see langword="null"/>.</summary>
    public string? Code { get; }

    /// <summary><see langword="true"/> for <see cref="EmailSendOutcome.Sent"/>.</summary>
    public bool IsSent => Outcome == EmailSendOutcome.Sent;

    /// <summary>The provider accepted the message.</summary>
    public static EmailSendResult Sent() => new(EmailSendOutcome.Sent, null, null);

    /// <summary>The provider asked to wait <paramref name="retryAfter"/> (must be positive).</summary>
    public static EmailSendResult Throttled(TimeSpan retryAfter) =>
        retryAfter > TimeSpan.Zero
            ? new(EmailSendOutcome.Throttled, retryAfter, "throttled")
            : throw new ArgumentOutOfRangeException(nameof(retryAfter), "The wait must be positive.");

    /// <summary>A temporary failure with a short <paramref name="code"/>.</summary>
    public static EmailSendResult TransientFailure(string code) => new(EmailSendOutcome.TransientFailure, null, Normalised(code));

    /// <summary>A failure that retrying cannot fix, with a short <paramref name="code"/>.</summary>
    public static EmailSendResult PermanentFailure(string code) => new(EmailSendOutcome.PermanentFailure, null, Normalised(code));

    private static string Normalised(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        // Only [A-Za-z0-9._-] survives, everything else becomes "_" (so no free text, address or line break from a provider reaches a log or
        // a database column), then the length cap. The same rule for every service that uses the block.
        var trimmed = code.Trim();
        var clean = string.Create(trimmed.Length, trimmed, static (span, source) =>
        {
            for (var index = 0; index < span.Length; index++)
            {
                var c = source[index];
                span[index] = char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '_';
            }
        });
        return clean.Length <= MaxCodeLength ? clean : clean[..MaxCodeLength];
    }
}
