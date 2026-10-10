namespace Auth.Api.Features.Users;

/// <summary>Grant request. The role is the only member; any other member is ignored.</summary>
/// <param name="Role">The role to grant: exactly <c>Moderator</c> or <c>Admin</c> (case-sensitive). <c>User</c> is the baseline and cannot be granted. Example: Moderator</param>
public sealed record GrantRoleRequest(string? Role);
