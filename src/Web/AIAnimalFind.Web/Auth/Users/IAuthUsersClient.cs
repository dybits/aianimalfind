namespace AIAnimalFind.Web.Auth.Users;

/// <summary>
/// The calls of the Admin role management (<c>/api/auth/users</c>). The Bearer token is the signed-in Admin's own session token; Auth
/// re-reads the caller's roles on every call. No response text, token or exception leaves the implementation and nothing is retried.
/// </summary>
internal interface IAuthUsersClient
{
    /// <summary><c>GET /api/auth/users</c>: a page of users, optionally by email prefix and role.</summary>
    /// <param name="emailPrefix">The email prefix (3-254 characters, checked by the page), or <see langword="null"/> for all.</param>
    /// <param name="role">The role filter (User, Moderator, Admin), or <see langword="null"/> for all.</param>
    /// <param name="page">The page, 1 to 1,000,000.</param>
    /// <param name="pageSize">The page size, 1 to 50.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    Task<UsersResult<UserPageWire>> ListAsync(string? emailPrefix, string? role, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary><c>POST /api/auth/users/{userId}/roles</c>: <paramref name="role"/> is Moderator or Admin (checked before the call).</summary>
    Task<UsersResult<UserRolesWire>> GrantAsync(Guid userId, string role, CancellationToken cancellationToken);

    /// <summary><c>DELETE /api/auth/users/{userId}/roles/{role}</c>: <paramref name="role"/> is Moderator or Admin (checked before the call).</summary>
    Task<UsersResult<UserRolesWire>> RevokeAsync(Guid userId, string role, CancellationToken cancellationToken);
}
