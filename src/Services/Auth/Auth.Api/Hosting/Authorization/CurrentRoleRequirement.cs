using Auth.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;

namespace Auth.Api.Hosting.Authorization;

/// <summary>
/// Satisfied when the caller <b>currently</b> holds one of the accepted roles in the database (not merely in the access token).
/// The role hierarchy of the platform lives in the two instances below (ADR-0010, D4): an Admin passes a Moderator check, a
/// Moderator does not pass an Admin check. Tokens and <c>me</c> still carry exactly the stored roles.
/// </summary>
/// <param name="AcceptedRoles">Any one of these role names (ordinal) satisfies the requirement.</param>
internal sealed record CurrentRoleRequirement(IReadOnlyList<string> AcceptedRoles) : IAuthorizationRequirement
{
    /// <summary>Only an Admin.</summary>
    public static CurrentRoleRequirement Admin { get; } = new([RoleNames.Admin]);

    /// <summary>A Moderator or an Admin (Admin implies Moderator).</summary>
    public static CurrentRoleRequirement Moderator { get; } = new([RoleNames.Moderator, RoleNames.Admin]);

    /// <summary>Whether the role name is accepted (ordinal comparison).</summary>
    public bool Accepts(string role) => AcceptedRoles.Contains(role, StringComparer.Ordinal);
}
