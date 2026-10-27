namespace AIAnimalFind.Web.Auth.Account;

/// <summary>Why an account-API call produced no usable answer. Logged, never rendered.</summary>
internal enum AccountUnavailableReason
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
/// An answer of the account API that is not the expected success. Carries only what the UI and the logs may use; never a body text.
/// </summary>
/// <param name="StatusCode">The HTTP status, or <see langword="null"/> when there was no answer.</param>
/// <param name="Code">The stable problem code from the problem type (<c>last-admin</c>), or <see langword="null"/>.</param>
/// <param name="RetryAfter">The wait from <c>Retry-After</c> of a 429.</param>
/// <param name="TraceId">Auth's trace id, for the log only.</param>
/// <param name="Reason">Set when there was no usable answer (<see cref="IsUnavailable"/>).</param>
internal sealed record AccountFailure(int? StatusCode, string? Code, TimeSpan? RetryAfter, string? TraceId, AccountUnavailableReason? Reason)
{
    internal const string ReauthenticationFailedCode = "reauthentication-failed";
    internal const string ReauthenticationLockedCode = "reauthentication-locked";
    internal const string LastAdminCode = "last-admin";
    internal const string RoleChangeInProgressCode = "role-change-in-progress";
    internal const string AccountDeletedCode = "account-deleted";

    /// <summary>True when Auth did not answer or answered with something unusable.</summary>
    public bool IsUnavailable => Reason is not null;

    /// <summary>The account is deleted already (410): the person is signed out like after a successful deletion.</summary>
    public bool IsAlreadyDeleted => StatusCode == StatusCodes.Status410Gone;

    public static AccountFailure Unavailable(AccountUnavailableReason reason, int? statusCode = null, string? traceId = null) =>
        new(statusCode, null, null, traceId, reason);
}

/// <summary>The result of one account-API call: a value or an <see cref="AccountFailure"/>.</summary>
/// <typeparam name="T">The value of a successful call.</typeparam>
internal sealed class AccountResult<T>
{
    private readonly T? _value;
    private readonly AccountFailure? _failure;

    private AccountResult(T? value, AccountFailure? failure)
    {
        _value = value;
        _failure = failure;
    }

    public bool IsSuccess => _failure is null;

    /// <summary>The value of a successful call.</summary>
    public T Value => _failure is null ? _value! : throw new InvalidOperationException("The Auth call failed; there is no value.");

    /// <summary>The failure of an unsuccessful call.</summary>
    public AccountFailure Failure => _failure ?? throw new InvalidOperationException("The Auth call succeeded; there is no failure.");

    public static AccountResult<T> Success(T value) => new(value, null);

    public static AccountResult<T> Failed(AccountFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return new AccountResult<T>(default, failure);
    }
}
