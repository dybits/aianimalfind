namespace Auth.Api.Features.Users;

/// <summary>
/// A user as an Admin sees them in the lookup. There is deliberately no password hash, security stamp, lockout state or token
/// member: the response cannot leak what the type does not have.
/// </summary>
/// <param name="Id">The account id (GUID); use it for the grant and revoke operations.</param>
/// <param name="Email">The account email address (lower case).</param>
/// <param name="Roles">The roles held now, least to most privileged.</param>
/// <param name="EmailProvenByGoogle">
/// True when the account has a Google login that came from an authoritative email (Gmail, or a Workspace address in its own
/// domain). Only such accounts can be granted Moderator or Admin.
/// </param>
/// <param name="SignInMethods">How the account can sign in: <c>password</c>, <c>google</c> or both.</param>
/// <param name="CreatedAt">When the account was created (UTC).</param>
public sealed record UserSummaryResponse(
    Guid Id,
    string Email,
    IReadOnlyList<string> Roles,
    bool EmailProvenByGoogle,
    IReadOnlyList<string> SignInMethods,
    DateTimeOffset CreatedAt);
