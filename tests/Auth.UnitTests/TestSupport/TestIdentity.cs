using Auth.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Auth.UnitTests.TestSupport;

/// <summary>
/// A real <see cref="UserManager{TUser}"/> configured exactly like production (<c>AddAuthIdentityCore</c>: unique email,
/// password policy, lockout) over an <see cref="InMemoryUserStore"/>. The password hasher, the clock and the logger
/// factory can be replaced.
/// </summary>
internal sealed class TestIdentity : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    private TestIdentity(ServiceProvider provider, InMemoryUserStore store)
    {
        _provider = provider;
        _scope = provider.CreateScope();
        Store = store;
        Attempts = new InMemoryLoginAttemptGate(store, _scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<IdentityOptions>>());
        Transactions = new InMemoryTransactionRunner(store);
        UserManager = _scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        PasswordHasher = _scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>();
    }

    public InMemoryUserStore Store { get; }

    public InMemoryLoginAttemptGate Attempts { get; }

    public InMemoryUserEntryDetacher Detacher { get; } = new();

    public InMemoryTransactionRunner Transactions { get; }

    public UserManager<AppUser> UserManager { get; }

    public IPasswordHasher<AppUser> PasswordHasher { get; }

    public static TestIdentity Create(
        IPasswordHasher<AppUser>? hasher = null,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null,
        IDictionary<string, string?>? configuration = null)
    {
        var store = new InMemoryUserStore();
        var services = new ServiceCollection();

        if (loggerFactory is null)
        {
            services.AddLogging();
        }
        else
        {
            services.AddSingleton(loggerFactory);
            services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        }

        services.AddSingleton(timeProvider ?? TimeProvider.System);
        services.AddSingleton<IUserStore<AppUser>>(store);

        // Registered first so that AddAuthIdentityCore (TryAdd) keeps the replacement.
        if (hasher is not null)
        {
            services.AddSingleton(hasher);
        }

        services.AddAuthIdentityCore(TestConfiguration.Build(configuration));

        return new TestIdentity(services.BuildServiceProvider(), store);
    }

    /// <summary>Registers an account the way registration does, but directly through the manager.</summary>
    public async Task<AppUser> AddUserAsync(string email, string password, string role = RoleNames.User)
    {
        var user = new AppUser { UserName = email, Email = email, CreatedAt = DateTimeOffset.UtcNow };
        (await UserManager.CreateAsync(user, password)).Succeeded.ShouldBeTrue();
        (await UserManager.AddToRoleAsync(user, role)).Succeeded.ShouldBeTrue();
        return user;
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
    }
}
