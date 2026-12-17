using AIAnimalFind.Email;
using Auth.Api.Features.CurrentUser;
using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Features.Login;
using Auth.Api.Features.Logout;
using Auth.Api.Features.Refresh;
using Auth.Api.Features.Register;
using Auth.Api.Features.Users;
using Auth.Api.Hosting;
using Auth.Infrastructure.Accounts;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Google;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Roles;
using Auth.Infrastructure.Tokens;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging;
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

    /// <param name="bootstrapAdminEmail">The configured first-Admin bootstrap email (a fake address), or <see langword="null"/> for none.</param>
    public AuthFlowFixture(string? bootstrapAdminEmail = null)
    {
        Audit = new AuditHarness();
        Time = new FakeTimeProvider(Start);
        Identity = TestIdentity.Create(timeProvider: Time, loggerFactory: Audit.LoggerFactory);
        Sessions = new InMemoryRefreshSessionRepository(
            userId => Identity.Store.Users.FirstOrDefault(user => user.Id == userId) is { } stored ? stored.SecurityStamp ?? string.Empty : null);

        var refreshService = new RefreshTokenService(Sessions, new RandomRefreshTokenGenerator(), Options.Create(new RefreshTokenOptions()), Time, Audit.Audit);
        var issuer = new AccessTokenIssuer(Options.Create(TestSigningKeys.Options()), _keys, Time);

        // E-mail verification over the same fake database: the real service, an in-memory token table and a sender that records the mails.
        VerificationStore = new InMemoryEmailVerificationStore(Identity.Store);
        var sender = new Mock<IEmailSender>();
        sender.Setup(mail => mail.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback((EmailMessage message, CancellationToken _) => SentMail.Add(message))
            .ReturnsAsync(EmailSendResult.Sent());
        Verification = new EmailVerificationService(
            VerificationStore,
            Identity.Transactions,
            new EmailVerificationTokenGenerator(),
            sender.Object,
            new EmailSendThrottle(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 100, MaxPerHour = 1000 })),
            new FakeSendBudget(),
            new FakeEmailSendLog(),
            new DeletionConfirmationBacklog(),
            Options.Create(new EmailVerificationOptions()),
            Options.Create(new EmailSenderOptions { WebBaseUrl = "https://app.example.test" }),
            Identity.UserManager,
            TestRemoval.Off(),
            Time,
            Audit.Audit,
            Audit.LoggerFactory.CreateLogger<EmailVerificationService>());

        Register = new RegisterHandler(Identity.UserManager, Identity.Transactions, Mock.Of<IUniqueConstraintDetector>(), Time, Audit.Audit, NullLogger<RegisterHandler>.Instance, Verification, TestRemoval.Off());
        Login = new LoginHandler(Identity.UserManager, Identity.Attempts, Identity.Detacher, new DummyPasswordHash(Identity.PasswordHasher), issuer, refreshService, Audit.Audit, Time, Options.Create(new LoginOptions { MinResponseDuration = TimeSpan.Zero }), NullLogger<LoginHandler>.Instance);
        Refresh = new RefreshHandler(refreshService, issuer, Identity.UserManager, Audit.Audit);
        Logout = new LogoutHandler(refreshService);
        Me = new MeHandler(Identity.UserManager, TestRemoval.Off());

        // Google sign-in over the same fake database, clock and audit log: the real validator (fake keys), account service and handler.
        GoogleKeys = new FakeGoogleSigningKeySource();
        GoogleRedemptions = new InMemoryGoogleSignInRedemptionStore(Time);
        Roles = new InMemoryRoleMembershipRepository(Identity.UserManager, Identity.Store);
        Bootstrap = new BootstrapAdminRule(Options.Create(new BootstrapAdminOptions { BootstrapAdminEmail = bootstrapAdminEmail }), Roles);
        RoleService = new RoleManagementService(Roles, Sessions, Identity.Transactions, Time);
        RoleChanges = new RoleChangeProcessor(RoleService, Audit.Audit);
        GrantRole = new GrantRoleHandler(RoleChanges);
        RevokeRole = new RevokeRoleHandler(RoleChanges);
        GoogleAccounts = new GoogleAccountService(Identity.UserManager, Sessions, Identity.Transactions, Mock.Of<IUniqueConstraintDetector>(), Bootstrap, Time);
        Google = new GoogleSignInHandler(
            new GoogleIdTokenValidator(GoogleKeys, Options.Create(new GoogleOptions { Enabled = true, ClientId = TestGoogleTokens.ClientId }), Time, NullLogger<GoogleIdTokenValidator>.Instance),
            GoogleRedemptions,
            GoogleAccounts,
            Identity.UserManager,
            Identity.Detacher,
            issuer,
            refreshService,
            Audit.Audit);
    }

    public AuditHarness Audit { get; }

    public FakeTimeProvider Time { get; }

    public TestIdentity Identity { get; }

    public InMemoryRefreshSessionRepository Sessions { get; }

    public InMemoryEmailVerificationStore VerificationStore { get; }

    public EmailVerificationService Verification { get; }

    /// <summary>Every verification mail that was handed to the (fake) provider.</summary>
    public List<EmailMessage> SentMail { get; } = [];

    public RegisterHandler Register { get; }

    public LoginHandler Login { get; }

    public RefreshHandler Refresh { get; }

    public LogoutHandler Logout { get; }

    public MeHandler Me { get; }

    public FakeGoogleSigningKeySource GoogleKeys { get; }

    public InMemoryGoogleSignInRedemptionStore GoogleRedemptions { get; }

    public InMemoryRoleMembershipRepository Roles { get; }

    public BootstrapAdminRule Bootstrap { get; }

    public RoleManagementService RoleService { get; }

    public RoleChangeProcessor RoleChanges { get; }

    public GrantRoleHandler GrantRole { get; }

    public RevokeRoleHandler RevokeRole { get; }

    public GoogleAccountService GoogleAccounts { get; }

    public GoogleSignInHandler Google { get; }

    /// <summary>A valid fake Google token for the current time of the fixture's clock.</summary>
    public GoogleTokenBuilder GoogleToken() => TestGoogleTokens.Valid(Time.GetUtcNow());

    public Task<Microsoft.AspNetCore.Http.HttpResults.Results<Ok<TokenResponse>, ProblemHttpResult, ProblemWithRetryAfter>> GoogleSignInResultAsync(string token, string verifier = TestGoogleTokens.Verifier) =>
        Google.HandleAsync(new GoogleSignInRequest(token, verifier), TestContext.Current.CancellationToken);

    public async Task<TokenResponse> GoogleSignInAsync(string? token = null, string verifier = TestGoogleTokens.Verifier) =>
        (await GoogleSignInResultAsync(token ?? GoogleToken().Build(), verifier)).Result.ShouldBeOfType<Ok<TokenResponse>>().Value!;

    /// <summary>The HTTP status of a Google sign-in (200, 401, 409, 503).</summary>
    public async Task<int> GoogleSignInStatusAsync(string token, string verifier = TestGoogleTokens.Verifier)
    {
        var result = await GoogleSignInResultAsync(token, verifier);
        return result.Result switch
        {
            Ok<TokenResponse> ok => ok.StatusCode,
            ProblemHttpResult problem => problem.StatusCode,
            ProblemWithRetryAfter retry => retry.Problem.StatusCode,
            _ => 0,
        };
    }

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
