namespace AIAnimalFind.Web.Auth.Account;

/// <summary>
/// The calls of the account deletion (<c>/api/auth/me/deletion</c>). The Bearer token is the signed-in person's own session token; Auth
/// acts on the token subject only. No response text, token or exception leaves the implementation and nothing is retried.
/// </summary>
internal interface IAuthAccountClient
{
    /// <summary><c>GET /api/auth/me/deletion</c>: which proof the account needs and whether the last-Admin rule blocks the deletion.</summary>
    Task<AccountResult<DeletionInfoWire>> GetDeletionInfoAsync(CancellationToken cancellationToken);

    /// <summary>
    /// <c>POST /api/auth/me/deletion</c>: deletes the account for good. Send the <paramref name="password"/> for a password account or the
    /// <paramref name="confirmationWord"/> for a Google-only account (the one the info asked for); the other stays <see langword="null"/>
    /// and is not sent. The password is never logged.
    /// </summary>
    Task<AccountResult<DeleteAccountWire>> DeleteAccountAsync(string? password, string? confirmationWord, CancellationToken cancellationToken);
}
