namespace Auth.Api.Features.Users;

/// <summary>The roles an account holds after a grant or revoke.</summary>
/// <param name="Id">The account id (GUID).</param>
/// <param name="Roles">The roles held now, least to most privileged, for example <c>["User","Moderator"]</c>.</param>
public sealed record UserRolesResponse(Guid Id, IReadOnlyList<string> Roles);
