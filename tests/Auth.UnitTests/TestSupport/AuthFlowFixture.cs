using Auth.Api.Features.CurrentUser;
using Auth.Api.Features.Login;
using Auth.Api.Features.Logout;
using Auth.Api.Features.Refresh;
using Auth.Api.Features.Register;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Tokens;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.TestSupport;

/// <summary>
/// Register, login, refresh, logout and who-am-I wired together with the real services (UserManager over the in-memory
/// store, the refresh-token service over the in-memory repository, the token issuer, the audit log). Only the
/// database is replaced. Every component logs into one collector, so tests can inspect everything that was logged.
/// </summary>
internal sealed class AuthFlowFixture : IDisposable
{
    public const string Password = "Sunny-Meadow-42";
    public static readonly DateTimeOffset Start = new(2026, 10, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly ConfigurationSigningKeyProvider _keys = TestSigningKeys.Provider();

    public AuthFlowFixture()
    {
        Audit = new AuditHarness();
        Time = new FakeTimeProvider(Start);
        Identity = TestIdentity.Create(timeProvider: Time, loggerFactory: Audit.LoggerFactory);
        Sessions = new InMemoryRefreshSessionRepository();

        var refreshService = new RefreshTokenService(Sessions, new RandomRefreshTokenGenerator(), Options.Create(new RefreshTokenOptions()), Time, Audit.Audit);
        var issuer = new AccessTokenIssuer(Options.Create(TestSigningKeys.Options()), _keys, Time);

        Register = new RegisterHandler(Identity.UserManager, Identity.Transactions, Mock.Of<IUniqueConstraintDetector>(), Time, Audit.Audit, NullLogger<RegisterHandler>.Instance);
        Login = new LoginHandler(Identity.UserManager, Identity.Attempts, Identity.Detacher, new DummyPasswordHash(Identity.PasswordHasher), issuer, refreshService, Audit.Audit, Time, Options.Create(new LoginOptions { MinResponseDuration = TimeSpan.Zero }), NullLogger<LoginHandler>.Instance);
        Refresh = new RefreshHandler(refreshService, issuer, Identity.UserManager, Audit.Audit);
        Logout = new LogoutHandler(refreshService);
        Me = new MeHandler(Identity.UserManager);
    }

    public AuditHarness Audit { get; }

    public FakeTimeProvider Time { get; }

    public TestIdentity Identity { get; }

    public InMemoryRefreshSessionRepository Sessions { get; }

    public RegisterHandler Register { get; }

    public LoginHandler Login { get; }

    public RefreshHandler Refresh { get; }

    public LogoutHandler Logout { get; }

    public MeHandler Me { get; }

    public async Task RegisterAsync(string email, string password = Password) =>
        (await Register.HandleAsync(new RegisterRequest(email, password), TestContext.Current.CancellationToken)).Result.ShouldBeOfType<Created<RegisterResponse>>();

    public async Task<TokenResponse> LoginAsync(string email, string password = Password) =>
        (await Login.HandleAsync(new LoginRequest(email, password), TestContext.Current.CancellationToken)).Result.ShouldBeOfType<Ok<TokenResponse>>().Value!;

    public async Task<int> RefreshStatusAsync(string? refreshToken)
    {
        var result = await Refresh.HandleAsync(new RefreshRequest(refreshToken), TestContext.Current.CancellationToken);
        return result.Result switch
        {
            Ok<TokenResponse> ok => ok.StatusCode,
            ProblemHttpResult problem => problem.StatusCode,
            _ => 0,
        };
    }

    public async Task<TokenResponse> RefreshAsync(string refreshToken) =>
        (await Refresh.HandleAsync(new RefreshRequest(refreshToken), TestContext.Current.CancellationToken)).Result.ShouldBeOfType<Ok<TokenResponse>>().Value!;

    public void Dispose()
    {
        Identity.Dispose();
        Audit.Dispose();
        _keys.Dispose();
    }
}
