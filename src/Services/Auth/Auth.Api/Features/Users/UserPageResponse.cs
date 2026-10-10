namespace Auth.Api.Features.Users;

/// <summary>One page of the admin user lookup.</summary>
/// <param name="Items">The users of the page, ordered by email and then id. Empty when nothing matches.</param>
/// <param name="Page">The page number returned (1-based).</param>
/// <param name="PageSize">The page size used.</param>
/// <param name="Total">How many users match the filters in all (0 when nothing matches).</param>
public sealed record UserPageResponse(IReadOnlyList<UserSummaryResponse> Items, int Page, int PageSize, int Total);
