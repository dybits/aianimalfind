using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Features.Users;

/// <summary>
/// Query of the admin user lookup. Every member is optional; no filter lists all users, paged. Query string members that are
/// not listed here are ignored.
/// </summary>
/// <param name="Email">Email prefix, 3 to 254 characters, matched case-insensitively from the start of the address. Example: ben@</param>
/// <param name="Role">Only users holding this role: <c>User</c>, <c>Moderator</c> or <c>Admin</c> (case-sensitive).</param>
/// <param name="Page">1-based page number (default 1).</param>
/// <param name="PageSize">Users per page, 1 to 50 (default 20).</param>
public sealed record ListUsersRequest(
    [FromQuery(Name = "email")] string? Email,
    [FromQuery(Name = "role")] string? Role,
    [FromQuery(Name = "page")] int? Page,
    [FromQuery(Name = "pageSize")] int? PageSize)
{
    /// <summary>The smallest email prefix that is accepted.</summary>
    public const int MinEmailLength = 3;

    /// <summary>The page size when none is given.</summary>
    public const int DefaultPageSize = 20;

    /// <summary>The largest page size.</summary>
    public const int MaxPageSize = 50;

    /// <summary>The highest page number (keeps the paging arithmetic far from overflow).</summary>
    public const int MaxPage = 1_000_000;
}
