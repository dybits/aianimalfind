namespace Main.Infrastructure.Auth;

/// <summary>
/// Auth's signing keys could not be obtained (no connection, a timeout, a wrong status, an oversized or unreadable document). The
/// message is a fixed sentence; it never contains the address, a response body or an SDK message. Authenticated endpoints answer
/// 503 <c>auth-keys-unavailable</c> instead of 401, so Web keeps the session (plan D5).
/// </summary>
public sealed class AuthKeysUnavailableException : Exception
{
    public AuthKeysUnavailableException()
        : base("The signing keys of the Auth service are unavailable.")
    {
    }

    public AuthKeysUnavailableException(string message)
        : base(message)
    {
    }

    public AuthKeysUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
