namespace Main.Domain.Authors;

/// <summary>
/// The account behind a still-valid access token was erased (FEAT-010), so nothing may be written for it. The handlers turn this
/// into 401 <c>account-deleted</c>. The message is a fixed sentence without user data.
/// </summary>
public sealed class AccountErasedException : Exception
{
    public AccountErasedException()
        : base("The account was deleted.")
    {
    }

    public AccountErasedException(string message)
        : base(message)
    {
    }

    public AccountErasedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
