using Auth.Infrastructure.Roles;

namespace Auth.UnitTests.TestSupport;

/// <summary>
/// A <see cref="ICurrentRoleReader"/> with a settable "database": the roles of each account id, and a call counter. An account
/// that was never set has no roles (like an unknown account).
/// </summary>
internal sealed class FakeCurrentRoleReader : ICurrentRoleReader
{
    private readonly Dictionary<Guid, string[]> _roles = [];

    public int Reads { get; private set; }

    /// <summary>The account ids that were looked up, in order (the policy must only ever look up the caller).</summary>
    public List<Guid> ReadIds { get; } = [];

    public FakeCurrentRoleReader Set(Guid userId, params string[] roles)
    {
        _roles[userId] = roles;
        return this;
    }

    public Task<IReadOnlyList<string>> GetRolesAsync(Guid userId, CancellationToken cancellationToken)
    {
        Reads++;
        ReadIds.Add(userId);
        return Task.FromResult<IReadOnlyList<string>>(_roles.TryGetValue(userId, out var roles) ? roles : []);
    }
}
