using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Auth.UnitTests.TestSupport;

/// <summary>
/// The in-memory twin of the erasure store: the pending records are a dictionary, the user delete goes through the same
/// <see cref="UserManager{TUser}"/> and store as the rest of a flow test. A call journal lets tests assert the order of steps.
/// </summary>
internal sealed class InMemoryAccountErasureStore(UserManager<AppUser> users, List<string>? journal = null) : IAccountErasureStore
{
    private readonly Dictionary<Guid, UserErasure> _rows = [];

    /// <summary>When true, <see cref="TryAddPendingAsync"/> behaves as if the primary key were already taken.</summary>
    public bool PrimaryKeyTaken { get; set; }

    public IReadOnlyDictionary<Guid, UserErasure> Rows => _rows;

    public void Seed(UserErasure row) => _rows[row.UserId] = row;

    public Task<bool> ExistsAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(_rows.ContainsKey(userId));

    public Task<bool> TryAddPendingAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        journal?.Add("add-pending");
        if (PrimaryKeyTaken || _rows.ContainsKey(userId))
        {
            return Task.FromResult(false);
        }

        _rows[userId] = UserErasure.Pending(userId, now);
        return Task.FromResult(true);
    }

    public async Task DeleteUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        journal?.Add("delete-user");
        var user = await users.FindByIdAsync(userId.ToString("D")) ?? throw new InvalidOperationException("unknown user");
        (await users.DeleteAsync(user)).Succeeded.ShouldBeTrue();
    }
}
