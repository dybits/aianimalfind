namespace Auth.Api.Features.AccountDeletion;

/// <summary>
/// Request to delete the caller's own account. Send the member that <c>GET /api/auth/me/deletion</c> asked for and nothing else:
/// an account with a password sends <c>password</c>, an account without one (Google only) sends <c>confirmationWord</c>.
/// </summary>
/// <param name="Password">The current password (at most 1024 characters). Only for accounts that have a password. Example: Sunny-Meadow-42</param>
/// <param name="ConfirmationWord">The word <c>DELETE</c> (at most 32 characters, surrounding spaces ignored). Only for Google-only accounts. Example: DELETE</param>
public sealed record DeleteAccountRequest(string? Password, string? ConfirmationWord);
