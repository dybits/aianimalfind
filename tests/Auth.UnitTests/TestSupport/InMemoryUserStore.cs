using Auth.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Auth.UnitTests.TestSupport;

/// <summary>
/// A minimal in-memory Identity store (contract-correct lookups by normalised name and email) so tests can use a real
/// <see cref="UserManager{TUser}"/> without a database. It does not model SQL constraints; the unique-index race is
/// tested with <see cref="CreateFailure"/> and a mocked detector.
/// </summary>
internal sealed class InMemoryUserStore :
    IUserPasswordStore<AppUser>,
    IUserEmailStore<AppUser>,
    IUserLockoutStore<AppUser>,
    IUserRoleStore<AppUser>,
    IUserSecurityStampStore<AppUser>,
    IUserLoginStore<AppUser>
{
    private readonly Dictionary<Guid, AppUser> _users = [];
    private readonly Dictionary<Guid, HashSet<string>> _roles = [];
    private readonly Dictionary<Guid, List<UserLoginInfo>> _logins = [];
    private readonly object _gate = new();

    /// <summary>When set, <see cref="CreateAsync"/> throws it (for example a <c>DbUpdateException</c>).</summary>
    public Exception? CreateFailure { get; set; }

    /// <summary>When set, <see cref="AddToRoleAsync"/> throws it (for example a missing role).</summary>
    public Exception? AddToRoleFailure { get; set; }

    /// <summary>Runs at the start of <see cref="CreateAsync"/>, after Identity validated the account (a concurrent request can win here).</summary>
    public Action? BeforeCreate { get; set; }

    /// <summary>
    /// Runs at the end of <see cref="FindByEmailAsync"/>, after its answer was computed: whatever it changes (a concurrent
    /// request creating the account) is invisible to that lookup but seen by the next one.
    /// </summary>
    public Action<string>? AfterEmailLookup { get; set; }

    /// <summary>When true, the next <see cref="UpdateAsync"/> reports a concurrency failure (the login gate changed the row), once.</summary>
    public bool FailNextUpdateWithConcurrency { get; set; }

    /// <summary>When set, <see cref="UpdateAsync"/> throws it once (for example a unique-index <c>DbUpdateException</c>) and clears it.</summary>
    public Exception? UpdateFailureOnce { get; set; }

    /// <summary>
    /// When true, every lookup hands out its own copy of the account, like separate <c>DbContext</c>s of parallel requests
    /// that each load the row once. The default (false) hands out the one stored instance.
    /// </summary>
    public bool SnapshotPerLookup { get; set; }

    public IReadOnlyCollection<AppUser> Users
    {
        get
        {
            lock (_gate)
            {
                return [.. _users.Values];
            }
        }
    }

    /// <summary>The role names of the user (the store keeps normalised names, like the EF store resolves them).</summary>
    public IReadOnlyCollection<string> RolesOf(Guid userId) => _roles.TryGetValue(userId, out var roles) ? [.. roles.Select(Canonical)] : [];

    /// <summary>The external logins (provider, provider key) of the user.</summary>
    public IReadOnlyList<(string Provider, string Key)> LoginsOf(Guid userId) =>
        _logins.TryGetValue(userId, out var logins) ? [.. logins.Select(login => (login.LoginProvider, login.ProviderKey))] : [];

    /// <summary>Adds an external login directly (the state of an account that signed in with Google before).</summary>
    public void SeedLogin(AppUser user, string provider, string providerKey)
    {
        lock (_gate)
        {
            if (!_logins.TryGetValue(user.Id, out var logins))
            {
                _logins[user.Id] = logins = [];
            }

            logins.Add(new UserLoginInfo(provider, providerKey, provider));
        }
    }

    public void Seed(AppUser user, params string[] roles)
    {
        lock (_gate)
        {
            if (user.Id == Guid.Empty)
            {
                user.Id = Guid.NewGuid();
            }

            _users[user.Id] = user;
            _roles[user.Id] = [.. roles.Select(role => role.ToUpperInvariant())];
        }
    }

    /// <summary>
    /// Runs the action on the stored account under the store lock: the atomicity of one SQL statement. Returns
    /// <see langword="null"/> when the account does not exist.
    /// </summary>
    public T? Atomic<T>(Guid userId, Func<AppUser, T> action)
        where T : class
    {
        lock (_gate)
        {
            return _users.TryGetValue(userId, out var user) ? action(user) : null;
        }
    }

    /// <summary>The same as <see cref="Atomic{T}"/> for value results.</summary>
    public T AtomicValue<T>(Guid userId, Func<AppUser?, T> action)
    {
        lock (_gate)
        {
            return action(_users.GetValueOrDefault(userId));
        }
    }

    /// <summary>
    /// Captures the accounts (as copies, so that a field changed in place is undone too), roles and logins so a test double
    /// of a database transaction can roll back.
    /// </summary>
    public Action Snapshot()
    {
        Dictionary<Guid, AppUser> users;
        Dictionary<Guid, HashSet<string>> roles;
        Dictionary<Guid, List<UserLoginInfo>> logins;
        lock (_gate)
        {
            users = _users.ToDictionary(pair => pair.Key, pair => Copy(pair.Value));
            roles = _roles.ToDictionary(pair => pair.Key, pair => new HashSet<string>(pair.Value));
            logins = _logins.ToDictionary(pair => pair.Key, pair => new List<UserLoginInfo>(pair.Value));
        }

        return () =>
        {
            lock (_gate)
            {
                _users.Clear();
                foreach (var pair in users)
                {
                    _users[pair.Key] = Copy(pair.Value);
                }

                _roles.Clear();
                foreach (var pair in roles)
                {
                    _roles[pair.Key] = pair.Value;
                }

                _logins.Clear();
                foreach (var pair in logins)
                {
                    _logins[pair.Key] = pair.Value;
                }
            }
        };
    }

    public Task<IdentityResult> CreateAsync(AppUser user, CancellationToken cancellationToken)
    {
        if (CreateFailure is not null)
        {
            throw CreateFailure;
        }

        BeforeCreate?.Invoke();

        lock (_gate)
        {
            if (user.Id == Guid.Empty)
            {
                user.Id = Guid.NewGuid();
            }

            _users[user.Id] = user;
        }

        return Task.FromResult(IdentityResult.Success);
    }

    public Task<IdentityResult> UpdateAsync(AppUser user, CancellationToken cancellationToken)
    {
        if (UpdateFailureOnce is { } failure)
        {
            UpdateFailureOnce = null;
            throw failure;
        }

        lock (_gate)
        {
            if (FailNextUpdateWithConcurrency)
            {
                FailNextUpdateWithConcurrency = false;
                return Task.FromResult(IdentityResult.Failed(new IdentityErrorDescriber().ConcurrencyFailure()));
            }

            // Like the EF store: the concurrency stamp the caller loaded must still be the stored one.
            if (_users.TryGetValue(user.Id, out var stored) && !ReferenceEquals(stored, user) && stored.ConcurrencyStamp != user.ConcurrencyStamp)
            {
                return Task.FromResult(IdentityResult.Failed(new IdentityErrorDescriber().ConcurrencyFailure()));
            }

            user.ConcurrencyStamp = Guid.NewGuid().ToString();
            _users[user.Id] = user;
        }

        return Task.FromResult(IdentityResult.Success);
    }

    public Task<IdentityResult> DeleteAsync(AppUser user, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _users.Remove(user.Id);
            _roles.Remove(user.Id);
        }

        return Task.FromResult(IdentityResult.Success);
    }

    private AppUser? Handout(AppUser? user) => user is null || !SnapshotPerLookup ? user : Copy(user);

    private static AppUser Copy(AppUser user) => new()
    {
        Id = user.Id,
        UserName = user.UserName,
        NormalizedUserName = user.NormalizedUserName,
        Email = user.Email,
        NormalizedEmail = user.NormalizedEmail,
        EmailConfirmed = user.EmailConfirmed,
        PasswordHash = user.PasswordHash,
        SecurityStamp = user.SecurityStamp,
        ConcurrencyStamp = user.ConcurrencyStamp,
        LockoutEnabled = user.LockoutEnabled,
        LockoutEnd = user.LockoutEnd,
        AccessFailedCount = user.AccessFailedCount,
        CreatedAt = user.CreatedAt,
    };

    public Task<AppUser?> FindByIdAsync(string userId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(Handout(Guid.TryParse(userId, out var id) && _users.TryGetValue(id, out var user) ? user : null));
        }
    }

    public Task<AppUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(Handout(_users.Values.FirstOrDefault(user => user.NormalizedUserName == normalizedUserName)));
        }
    }

    public Task<AppUser?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken)
    {
        AppUser? found;
        lock (_gate)
        {
            found = Handout(_users.Values.FirstOrDefault(user => user.NormalizedEmail == normalizedEmail));
        }

        AfterEmailLookup?.Invoke(normalizedEmail);
        return Task.FromResult(found);
    }

    public Task AddLoginAsync(AppUser user, UserLoginInfo login, CancellationToken cancellationToken)
    {
        SeedLogin(user, login.LoginProvider, login.ProviderKey);
        return Task.CompletedTask;
    }

    public Task RemoveLoginAsync(AppUser user, string loginProvider, string providerKey, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _logins.GetValueOrDefault(user.Id)?.RemoveAll(login => login.LoginProvider == loginProvider && login.ProviderKey == providerKey);
        }

        return Task.CompletedTask;
    }

    public Task<IList<UserLoginInfo>> GetLoginsAsync(AppUser user, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IList<UserLoginInfo>>(_logins.TryGetValue(user.Id, out var logins) ? [.. logins] : []);
        }
    }

    public Task<AppUser?> FindByLoginAsync(string loginProvider, string providerKey, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var owner = _logins.FirstOrDefault(pair => pair.Value.Any(login => login.LoginProvider == loginProvider && login.ProviderKey == providerKey)).Key;
            return Task.FromResult(owner != Guid.Empty && _users.TryGetValue(owner, out var user) ? Handout(user) : null);
        }
    }

    public Task<string> GetUserIdAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.Id.ToString());

    public Task<string?> GetUserNameAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.UserName);

    public Task SetUserNameAsync(AppUser user, string? userName, CancellationToken cancellationToken)
    {
        user.UserName = userName;
        return Task.CompletedTask;
    }

    public Task<string?> GetNormalizedUserNameAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.NormalizedUserName);

    public Task SetNormalizedUserNameAsync(AppUser user, string? normalizedName, CancellationToken cancellationToken)
    {
        user.NormalizedUserName = normalizedName;
        return Task.CompletedTask;
    }

    public Task SetPasswordHashAsync(AppUser user, string? passwordHash, CancellationToken cancellationToken)
    {
        user.PasswordHash = passwordHash;
        return Task.CompletedTask;
    }

    public Task<string?> GetPasswordHashAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.PasswordHash);

    public Task<bool> HasPasswordAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.PasswordHash is not null);

    public Task SetEmailAsync(AppUser user, string? email, CancellationToken cancellationToken)
    {
        user.Email = email;
        return Task.CompletedTask;
    }

    public Task<string?> GetEmailAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.Email);

    public Task<bool> GetEmailConfirmedAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.EmailConfirmed);

    public Task SetEmailConfirmedAsync(AppUser user, bool confirmed, CancellationToken cancellationToken)
    {
        user.EmailConfirmed = confirmed;
        return Task.CompletedTask;
    }

    public Task<string?> GetNormalizedEmailAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.NormalizedEmail);

    public Task SetNormalizedEmailAsync(AppUser user, string? normalizedEmail, CancellationToken cancellationToken)
    {
        user.NormalizedEmail = normalizedEmail;
        return Task.CompletedTask;
    }

    public Task<DateTimeOffset?> GetLockoutEndDateAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.LockoutEnd);

    public Task SetLockoutEndDateAsync(AppUser user, DateTimeOffset? lockoutEnd, CancellationToken cancellationToken)
    {
        user.LockoutEnd = lockoutEnd;
        return Task.CompletedTask;
    }

    public Task<int> IncrementAccessFailedCountAsync(AppUser user, CancellationToken cancellationToken)
    {
        user.AccessFailedCount++;
        return Task.FromResult(user.AccessFailedCount);
    }

    public Task ResetAccessFailedCountAsync(AppUser user, CancellationToken cancellationToken)
    {
        user.AccessFailedCount = 0;
        return Task.CompletedTask;
    }

    public Task<int> GetAccessFailedCountAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.AccessFailedCount);

    public Task<bool> GetLockoutEnabledAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.LockoutEnabled);

    public Task SetLockoutEnabledAsync(AppUser user, bool enabled, CancellationToken cancellationToken)
    {
        user.LockoutEnabled = enabled;
        return Task.CompletedTask;
    }

    public Task AddToRoleAsync(AppUser user, string roleName, CancellationToken cancellationToken)
    {
        if (AddToRoleFailure is not null)
        {
            throw AddToRoleFailure;
        }

        if (!_roles.TryGetValue(user.Id, out var roles))
        {
            _roles[user.Id] = roles = [];
        }

        roles.Add(roleName);
        return Task.CompletedTask;
    }

    public Task RemoveFromRoleAsync(AppUser user, string roleName, CancellationToken cancellationToken)
    {
        if (_roles.TryGetValue(user.Id, out var roles))
        {
            roles.Remove(roleName);
        }

        return Task.CompletedTask;
    }

    private static string Canonical(string normalizedRole) =>
        RoleNames.Seed.FirstOrDefault(role => string.Equals(role.Name, normalizedRole, StringComparison.OrdinalIgnoreCase))?.Name ?? normalizedRole;

    public Task<IList<string>> GetRolesAsync(AppUser user, CancellationToken cancellationToken) =>
        Task.FromResult<IList<string>>(_roles.TryGetValue(user.Id, out var roles) ? [.. roles.Select(Canonical)] : []);

    public Task<bool> IsInRoleAsync(AppUser user, string roleName, CancellationToken cancellationToken) =>
        Task.FromResult(_roles.TryGetValue(user.Id, out var roles) && roles.Contains(roleName));

    public Task<IList<AppUser>> GetUsersInRoleAsync(string roleName, CancellationToken cancellationToken) =>
        Task.FromResult<IList<AppUser>>([.. _users.Values.Where(user => _roles.TryGetValue(user.Id, out var roles) && roles.Contains(roleName))]);

    public Task SetSecurityStampAsync(AppUser user, string stamp, CancellationToken cancellationToken)
    {
        user.SecurityStamp = stamp;
        return Task.CompletedTask;
    }

    public Task<string?> GetSecurityStampAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.SecurityStamp);

    public void Dispose()
    {
    }
}
