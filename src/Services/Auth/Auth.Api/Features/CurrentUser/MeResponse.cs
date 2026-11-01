namespace Auth.Api.Features.CurrentUser;

/// <summary>The caller's own account. It never contains a password hash, lockout data or the security stamp.</summary>
/// <param name="Id">The account id (GUID).</param>
/// <param name="Email">The account email address (lower case).</param>
/// <param name="Roles">The roles of the account, for example <c>User</c>.</param>
/// <param name="CreatedAt">When the account was created (UTC).</param>
/// <param name="EmailVerified"><see langword="true"/> when the e-mail address is verified (link followed, or proven by Google); contact requests need it.</param>
public sealed record MeResponse(Guid Id, string Email, IReadOnlyList<string> Roles, DateTimeOffset CreatedAt, bool EmailVerified);
