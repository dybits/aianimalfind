namespace Auth.Api.Features.AccountDeletion;

/// <summary>The account is deleted. This is the point of no return; nothing can be undone.</summary>
/// <param name="DeletedAt">When the account was deleted (UTC).</param>
/// <param name="DataErasure">
/// <c>Completed</c>: Main confirmed that it erased the listings, photos and report texts of the account. <c>Pending</c>: Main could not be
/// reached in time; the account is already gone and the erasure is repeated automatically (at the latest within 30 days).
/// </param>
public sealed record DeleteAccountResponse(DateTimeOffset DeletedAt, string DataErasure);
