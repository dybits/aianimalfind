namespace AIAnimalFind.Web.Auth;

/// <summary>Why an Auth call produced no usable answer. Logged, never rendered.</summary>
internal enum AuthUnavailableReason
{
    /// <summary>The per-call timeout elapsed.</summary>
    Timeout,

    /// <summary>No connection (DNS, TLS, refused, reset, oversized response).</summary>
    ConnectionFailed,

    /// <summary>Auth answered 5xx.</summary>
    ServerError,

    /// <summary>The answer could not be read (not JSON, a required member missing).</summary>
    InvalidResponse,
}

/// <summary>An answer that is not the expected success. Carries only what the UI and the logs may use; never a body text.</summary>
/// <param name="StatusCode">The HTTP status, or <see langword="null"/> when there was no answer.</param>
/// <param name="FieldErrors">Field name to messages of a 400 (never rendered; the mapper picks Web's own text).</param>
/// <param name="RetryAfter">The wait from <c>Retry-After</c> of a 429.</param>
/// <param name="TraceId">Auth's trace id from the ProblemDetails, for the log only.</param>
/// <param name="Reason">Set when there was no usable answer (<see cref="IsUnavailable"/>).</param>
/// <param name="ProblemCode">The stable code of the problem type (<c>verification-link-expired</c>), or <see langword="null"/>; never Auth's text.</param>
/// <param name="RetryAt">When a refused resend may be retried (UTC), or <see langword="null"/>.</param>
/// <param name="GoogleEmailNotVerified">
/// True only for the 401 of a Google sign-in whose detail is exactly Auth's "email not verified" constant. The text itself is
/// never kept: it only chooses between two fixed messages.
/// </param>
internal sealed record AuthCallFailure(
    int? StatusCode,
    IReadOnlyDictionary<string, string[]> FieldErrors,
    TimeSpan? RetryAfter,
    string? TraceId,
    AuthUnavailableReason? Reason,
    bool GoogleEmailNotVerified = false,
    string? ProblemCode = null,
    DateTimeOffset? RetryAt = null)
{
    internal static readonly IReadOnlyDictionary<string, string[]> NoFieldErrors = new Dictionary<string, string[]>();

    /// <summary>True when Auth did not answer or answered with something unusable (timeout, no connection, 5xx, garbage).</summary>
    public bool IsUnavailable => Reason is not null;

    /// <summary>The status to hand to <see cref="AuthProblemMapper"/>: <see langword="null"/> when Auth gave no usable answer.</summary>
    public int? MappableStatus => IsUnavailable ? null : StatusCode;

    public static AuthCallFailure Unavailable(AuthUnavailableReason reason, int? statusCode = null, string? traceId = null, string? problemCode = null) =>
        new(statusCode, NoFieldErrors, null, traceId, reason, ProblemCode: problemCode);
}

/// <summary>The result of one Auth call: a value or an <see cref="AuthCallFailure"/>.</summary>
/// <typeparam name="T">The value of a successful call.</typeparam>
internal sealed class AuthResult<T>
{
    private readonly T? _value;
    private readonly AuthCallFailure? _failure;

    private AuthResult(T? value, AuthCallFailure? failure)
    {
        _value = value;
        _failure = failure;
    }

    public bool IsSuccess => _failure is null;

    /// <summary>The value of a successful call.</summary>
    public T Value => _failure is null ? _value! : throw new InvalidOperationException("The Auth call failed; there is no value.");

    /// <summary>The failure of an unsuccessful call.</summary>
    public AuthCallFailure Failure => _failure ?? throw new InvalidOperationException("The Auth call succeeded; there is no failure.");

    public static AuthResult<T> Success(T value) => new(value, null);

    public static AuthResult<T> Failed(AuthCallFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return new AuthResult<T>(default, failure);
    }
}

/// <summary>The value of a successful call that returns no data (register, logout).</summary>
internal readonly record struct AuthUnit;
