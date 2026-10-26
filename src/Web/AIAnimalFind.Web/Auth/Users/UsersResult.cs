namespace AIAnimalFind.Web.Auth.Users;

/// <summary>Why an Auth role-API call produced no usable answer. Logged, never rendered.</summary>
internal enum UsersUnavailableReason
{
    /// <summary>The per-call timeout elapsed.</summary>
    Timeout,

    /// <summary>No connection (DNS, TLS, refused, reset, oversized response).</summary>
    ConnectionFailed,

    /// <summary>Auth answered 5xx.</summary>
    ServerError,

    /// <summary>The answer could not be read.</summary>
    InvalidResponse,
}

/// <summary>
/// An answer of the Auth role API that is not the expected success. Carries only what the UI and the logs may use; never a body
/// text (BR-7).
/// </summary>
/// <param name="StatusCode">The HTTP status, or <see langword="null"/> when there was no answer.</param>
/// <param name="Code">The stable problem code from the problem type (<c>last-admin</c>), or <see langword="null"/>.</param>
/// <param name="RetryAfter">The wait from <c>Retry-After</c> of a 429.</param>
/// <param name="TraceId">Auth's trace id, for the log only.</param>
/// <param name="Reason">Set when there was no usable answer (<see cref="IsUnavailable"/>).</param>
internal sealed record UsersFailure(int? StatusCode, string? Code, TimeSpan? RetryAfter, string? TraceId, UsersUnavailableReason? Reason)
{
    internal const string LastAdminCode = "last-admin";
    internal const string RoleNotEligibleCode = "role-not-eligible";
    internal const string RoleChangeInProgressCode = "role-change-in-progress";

    /// <summary>True when Auth did not answer or answered with something unusable.</summary>
    public bool IsUnavailable => Reason is not null;

    public static UsersFailure Unavailable(UsersUnavailableReason reason, int? statusCode = null, string? traceId = null) =>
        new(statusCode, null, null, traceId, reason);
}

/// <summary>The result of one Auth role-API call: a value or a <see cref="UsersFailure"/>.</summary>
/// <typeparam name="T">The value of a successful call.</typeparam>
internal sealed class UsersResult<T>
{
    private readonly T? _value;
    private readonly UsersFailure? _failure;

    private UsersResult(T? value, UsersFailure? failure)
    {
        _value = value;
        _failure = failure;
    }

    public bool IsSuccess => _failure is null;

    /// <summary>The value of a successful call.</summary>
    public T Value => _failure is null ? _value! : throw new InvalidOperationException("The Auth call failed; there is no value.");

    /// <summary>The failure of an unsuccessful call.</summary>
    public UsersFailure Failure => _failure ?? throw new InvalidOperationException("The Auth call succeeded; there is no failure.");

    public static UsersResult<T> Success(T value) => new(value, null);

    public static UsersResult<T> Failed(UsersFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return new UsersResult<T>(default, failure);
    }
}
