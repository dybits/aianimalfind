namespace AIAnimalFind.Web.Auth.Account;

/// <summary>What the confirmation page must ask for (<c>DeletionInfoResponse</c> of Auth). Missing members are tolerated.</summary>
/// <param name="Reauthentication"><c>Password</c> or <c>ConfirmationWord</c>.</param>
/// <param name="BlockedReason"><c>LastAdmin</c> when the caller is the only Admin; otherwise <see langword="null"/>.</param>
internal sealed record DeletionInfoWire(string? Reauthentication, string? BlockedReason)
{
    internal const string PasswordMethod = "Password";
    internal const string ConfirmationWordMethod = "ConfirmationWord";
    internal const string LastAdminBlock = "LastAdmin";

    /// <summary>True when the account has no password and confirms by typing the word (anything unknown is treated as a password account).</summary>
    public bool UsesConfirmationWord => string.Equals(Reauthentication, ConfirmationWordMethod, StringComparison.Ordinal);

    /// <summary>True when the last-Admin rule blocks the deletion.</summary>
    public bool IsLastAdminBlocked => string.Equals(BlockedReason, LastAdminBlock, StringComparison.Ordinal);
}

/// <summary>The account is deleted (<c>DeleteAccountResponse</c> of Auth).</summary>
/// <param name="DeletedAt">When the account was deleted (UTC).</param>
/// <param name="DataErasure"><c>Completed</c> or <c>Pending</c>; the page treats both the same (the data is erased at the latest within 30 days).</param>
internal sealed record DeleteAccountWire(DateTimeOffset DeletedAt, string? DataErasure);

/// <summary>The only members of a ProblemDetails that Web reads from the account API. Titles, details and errors are never read.</summary>
internal sealed record AccountProblemWire(string? Type, string? TraceId);
