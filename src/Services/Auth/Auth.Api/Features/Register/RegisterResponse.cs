namespace Auth.Api.Features.Register;

/// <summary>The created account. It never contains a password, a hash or a token.</summary>
/// <param name="Id">The account id (GUID).</param>
/// <param name="Email">The normalised (trimmed, lower-case) email address.</param>
/// <param name="Roles">The roles of the account. Always exactly <c>User</c> after registration.</param>
/// <param name="CreatedAt">When the account was created (UTC).</param>
public sealed record RegisterResponse(Guid Id, string Email, IReadOnlyList<string> Roles, DateTimeOffset CreatedAt);
