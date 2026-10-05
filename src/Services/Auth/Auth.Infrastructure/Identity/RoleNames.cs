using System.Collections.Immutable;

namespace Auth.Infrastructure.Identity;

/// <summary>The platform roles and their fixed seed data. No endpoint assigns <see cref="Moderator"/> or <see cref="Admin"/>.</summary>
public static class RoleNames
{
    /// <summary>The role every new account receives (and the only one it can get).</summary>
    public const string User = "User";

    /// <summary>Reserved for moderation features; not assignable yet.</summary>
    public const string Moderator = "Moderator";

    /// <summary>Reserved for administration features; not assignable yet.</summary>
    public const string Admin = "Admin";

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
