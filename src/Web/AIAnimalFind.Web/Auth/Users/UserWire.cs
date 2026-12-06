namespace AIAnimalFind.Web.Auth.Users;

/// <summary>One user of the list as Auth answers it (<c>UserSummaryResponse</c>). Missing members are tolerated.</summary>
/// <param name="Id">The user id.</param>
/// <param name="Email">The email address (shown to Admins only).</param>
/// <param name="Roles">The held roles.</param>
/// <param name="StaffEligibility">Whether the email is proven for Moderator and Admin: <c>Eligible</c>, <c>EmailNotVerified</c> or <c>GoogleEmailNotAuthoritative</c> (read through <see cref="StaffEligibilityView"/>; missing or unknown means not eligible).</param>
/// <param name="SignInMethods">How the user signs in (for example Password, Google).</param>
/// <param name="CreatedAt">When the account was created.</param>
internal sealed record UserSummaryWire(
    Guid Id,
    string? Email,
    string[]? Roles,
    string? StaffEligibility,
    string[]? SignInMethods,
    DateTimeOffset CreatedAt);

/// <summary>One page of users (<c>UserPageResponse</c>).</summary>
/// <param name="Items">The users of the page.</param>
/// <param name="Page">The page number, from 1.</param>
/// <param name="PageSize">The page size.</param>
/// <param name="Total">The number of users matching the search.</param>
internal sealed record UserPageWire(UserSummaryWire[]? Items, int Page, int PageSize, int Total);

/// <summary>The roles of a user after a grant or revoke (<c>UserRolesResponse</c>).</summary>
/// <param name="Id">The user id.</param>
/// <param name="Roles">The roles now held.</param>
internal sealed record UserRolesWire(Guid Id, string[]? Roles);

/// <summary>The only members of a ProblemDetails that Web reads from the Auth role API.</summary>
internal sealed record UsersProblemWire(string? Type, string? TraceId);
