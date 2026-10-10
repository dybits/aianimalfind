namespace Auth.Infrastructure.Roles;

/// <summary>What an Admin asks the user directory for. The email prefix is already normalised (<c>EmailNormalizer</c>).</summary>
/// <param name="EmailPrefix">Normalised email prefix (case-insensitive match from the start of the address), or <see langword="null"/> for no email filter.</param>
/// <param name="Role">Only users holding this role (<c>User</c>, <c>Moderator</c> or <c>Admin</c>), or <see langword="null"/>.</param>
/// <param name="Page">1-based page number.</param>
/// <param name="PageSize">Users per page.</param>
public sealed record UserDirectoryQuery(string? EmailPrefix, string? Role, int Page, int PageSize);

/// <summary>
/// One user of the directory. It never carries the password hash, the security stamp, lockout data or any token: the projection
/// reads only these columns.
/// </summary>
/// <param name="Id">The account id.</param>
/// <param name="Email">The stored email.</param>
/// <param name="Roles">The roles held, least to most privileged.</param>
/// <param name="EmailProvenByGoogle">True when the account has a Google login that came from an authoritative email (eligible for Moderator and Admin).</param>
/// <param name="HasPassword">Whether the account can sign in with a password.</param>
/// <param name="HasGoogleLogin">Whether the account has a Google login.</param>
/// <param name="CreatedAt">When the account was created (UTC).</param>
public sealed record UserDirectoryItem(
    Guid Id,
    string Email,
    IReadOnlyList<string> Roles,
    bool EmailProvenByGoogle,
    bool HasPassword,
    bool HasGoogleLogin,
    DateTimeOffset CreatedAt);

/// <summary>One page of the directory and the total number of matching users.</summary>
/// <param name="Items">The users of the page.</param>
/// <param name="Total">How many users match the filters in all.</param>
public sealed record UserDirectoryPage(IReadOnlyList<UserDirectoryItem> Items, int Total);

/// <summary>Read-only, paged lookup of users for Admins (US-10).</summary>
public interface IUserDirectory
{
    /// <summary>Finds a page of users, ordered by email and then id. No filter returns every user, paged.</summary>
    Task<UserDirectoryPage> SearchAsync(UserDirectoryQuery query, CancellationToken cancellationToken);
}
