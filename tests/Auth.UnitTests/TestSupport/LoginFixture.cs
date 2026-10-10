using Auth.Api.Features.Login;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.TestSupport;

/// <summary>
/// A <see cref="LoginHandler"/> over a real <see cref="UserManager{TUser}"/> and a real access-token issuer. The refresh
/// service is a strict mock, so any unexpected call (for example a refresh session for a failed login) fails the test.
/// </summary>
internal sealed class LoginFixture : IDisposable
{
    public const string RefreshTokenValue = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    public static readonly Guid SessionId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    // The real time, truncated to whole seconds (JWT times are seconds). Identity compares lockout end dates with the system clock,
    // so each fixture's fake clock must start close to it. It is read per fixture, never once per process: a static value drifts
    // away from the system clock during a long test run and made lockout tests that mix both clocks fail on slow agents.
    public static DateTimeOffset Now => new(DateTimeOffset.UtcNow.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero);

    private readonly ConfigurationSigningKeyProvider _keys = TestSigningKeys.Provider();

    public LoginFixture(IPasswordHasher<AppUser>? hasher = null, TimeSpan? floor = null, Func<TestIdentity, ILoginAttemptGate>? gate = null)
    {
        Audit = new AuditHarness();
        StartedAt = Now;
        Time = new FakeTimeProvider(StartedAt);
        Identity = TestIdentity.Create(hasher, Time, Audit.LoggerFactory);
        RefreshTokens = new Mock<IRefreshTokenService>(MockBehavior.Strict);
        Handler = new LoginHandler(
            Identity.UserManager,
            gate?.Invoke(Identity) ?? Identity.Attempts,
            Identity.Detacher,
            new DummyPasswordHash(Identity.PasswordHasher),
            new AccessTokenIssuer(Options.Create(TestSigningKeys.Options()), _keys, Time),
            RefreshTokens.Object,
            Audit.Audit,
            Time,
            Options.Create(new LoginOptions { MinResponseDuration = floor ?? TimeSpan.Zero }),
            LoginLogger);
    }

    public FakeLogger<LoginHandler> LoginLogger { get; } = new();

    public AuditHarness Audit { get; }

    /// <summary>Where this fixture's fake clock started (whole seconds, close to the system clock at construction).</summary>
    public DateTimeOffset StartedAt { get; }

    public FakeTimeProvider Time { get; }

    public TestIdentity Identity { get; }

    public Mock<IRefreshTokenService> RefreshTokens { get; }

    public LoginHandler Handler { get; }

    /// <summary>Lets <c>IssueForNewSessionAsync</c> succeed and returns its call count through the mock.</summary>
    public void AllowSessionCreation() =>
        RefreshTokens
            .Setup(service => service.IssueForNewSessionAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IssuedRefreshToken(RefreshTokenValue, TimeSpan.FromDays(14), SessionId));

    public Task<Microsoft.AspNetCore.Http.HttpResults.Results<Microsoft.AspNetCore.Http.HttpResults.Ok<TokenResponse>, Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>> LoginAsync(string? email, string? password) =>
        Handler.HandleAsync(new LoginRequest(email, password), TestContext.Current.CancellationToken);

    public void Dispose()
    {
        Identity.Dispose();
        Audit.Dispose();
        _keys.Dispose();
    }
}
