namespace Auth.Api.Features.AccountDeletion;

/// <summary>What the confirmation page must ask for before the account can be deleted.</summary>
/// <param name="Reauthentication">How the caller confirms: <c>Password</c> (the account has a password) or <c>ConfirmationWord</c> (Google-only account: type DELETE).</param>
/// <param name="BlockedReason">Why deletion is not possible now: <c>LastAdmin</c> (the caller is the only Admin), otherwise <see langword="null"/>.</param>
public sealed record DeletionInfoResponse(string Reauthentication, string? BlockedReason);
