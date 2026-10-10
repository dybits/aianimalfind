using System.Collections.Immutable;

namespace Auth.Infrastructure.Identity;

/// <summary>
/// The platform roles and their fixed seed data. Only an Admin grants or revokes <see cref="Moderator"/> or <see cref="Admin"/>
/// (the role management endpoints) and the first Admin comes from the bootstrap rule; <see cref="User"/> is the baseline that
/// is neither granted nor revoked.
/// </summary>
public static class RoleNames
{
    /// <summary>The role every new account receives (and the only one it can get).</summary>
    public const string User = "User";

    /// <summary>Moderation. Granted and revoked by an Admin; an Admin passes every Moderator check (D4).</summary>
    public const string Moderator = "Moderator";

    /// <summary>Administration, including role management. Granted by an Admin or by the first-Admin bootstrap.</summary>
    public const string Admin = "Admin";

    /// <summary>The roles an Admin can grant and revoke (ordinal names). <see cref="User"/> is not among them.</summary>
    public static ImmutableArray<string> Grantable { get; } = [Moderator, Admin];

    /// <summary>Orders role names the way the API lists them: User, Moderator, Admin (least to most privileged); unknown names last, alphabetically.</summary>
    public static IReadOnlyList<string> InCanonicalOrder(IEnumerable<string> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);

        string[] order = [User, Moderator, Admin];
        return
        [
            .. roles
                .Distinct(StringComparer.Ordinal)
                .OrderBy(role => Array.IndexOf(order, role) is var index and >= 0 ? index : order.Length)
                .ThenBy(role => role, StringComparer.Ordinal),
        ];
    }

    /// <summary>Whether the text is exactly (ordinal, case-sensitive) the name of a role an Admin can grant or revoke.</summary>
    public static bool IsGrantable(string? role) => role is not null && Grantable.Contains(role, StringComparer.Ordinal);

    /// <summary>
    /// The seeded roles. Ids and concurrency stamps are fixed so that the seed is part of the initial migration
    /// and restarting the service can never create duplicates.
    /// </summary>
    public static ImmutableArray<RoleSeed> Seed { get; } =
    [
        new(Guid.Parse("dfb38e06-738b-435f-955d-7058a3111afa"), User, "7f1d0f0c-6a3e-4a8b-9a53-0d9d6c3f2a01"),
        new(Guid.Parse("3d29595a-b73d-40ed-9c01-2eff1d2045f5"), Moderator, "7f1d0f0c-6a3e-4a8b-9a53-0d9d6c3f2a02"),
        new(Guid.Parse("61147703-f951-4764-a1ae-e1513e58fb77"), Admin, "7f1d0f0c-6a3e-4a8b-9a53-0d9d6c3f2a03"),
    ];
}

/// <summary>A role row of the seed.</summary>
/// <param name="Id">Fixed primary key.</param>
/// <param name="Name">Role name.</param>
/// <param name="ConcurrencyStamp">Fixed concurrency stamp (keeps the migration deterministic).</param>
public sealed record RoleSeed(Guid Id, string Name, string ConcurrencyStamp);
