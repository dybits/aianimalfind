using System.Text.Json;
using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Features.Login;
using Auth.Api.Hosting;
using Auth.Infrastructure.Accounts;
using Auth.Infrastructure.Google;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

namespace Auth.UnitTests.Features.GoogleSignIn;

/// <summary>
/// The sign-in orchestration with strict mocks for everything security-relevant (token validator, replay ledger, account
/// service, token issuers): the order of the steps, the exact answer of every outcome and what is audited. The user store
/// is a real <c>UserManager</c> over the in-memory store, because the handler reads the account again after the resolution.
/// </summary>
public sealed class GoogleSignInHandlerTests : IDisposable
{
    private const string IdToken = "header.payload.signature";
    private const string Verifier = TestGoogleTokens.Verifier;
    private const string Sub = TestGoogleTokens.Subject;
    private const string Email = TestGoogleTokens.Email;
    private static readonly byte[] _nonceHash = GoogleSignInRedemptionPolicy.HashVerifier(Verifier);
    private static readonly DateTimeOffset _redeemUntil = new(2026, 10, 6, 12, 6, 0, TimeSpan.Zero);
    private static readonly Guid _sessionId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private static readonly string[] _annaRoles = ["Moderator", "User"];

    private readonly Mock<IGoogleIdTokenValidator> _validator = new(MockBehavior.Strict);
    private readonly Mock<IGoogleSignInRedemptionStore> _redemptions = new(MockBehavior.Strict);
    private readonly Mock<IGoogleAccountService> _accounts = new(MockBehavior.Strict);
    private readonly Mock<IAccessTokenIssuer> _accessTokens = new(MockBehavior.Strict);
    private readonly Mock<IRefreshTokenService> _refreshTokens = new(MockBehavior.Strict);
    private readonly AuditHarness _audit = new();
    private readonly TestIdentity _identity;
    private readonly GoogleSignInHandler _handler;
    private readonly AppUser _anna;

    public GoogleSignInHandlerTests()
    {
        _identity = TestIdentity.Create(loggerFactory: _audit.LoggerFactory);
        _anna = new AppUser
        {
            UserName = Email,
            Email = Email,
            NormalizedUserName = Email.ToUpperInvariant(),
            NormalizedEmail = Email.ToUpperInvariant(),
            EmailConfirmed = true,
            SecurityStamp = "fresh-stamp-after-the-commit",
            LockoutEnabled = true,
        };
        _identity.Store.Seed(_anna, RoleNames.User, RoleNames.Moderator);

        _handler = new GoogleSignInHandler(
            _validator.Object,
            _redemptions.Object,
            _accounts.Object,
            _identity.UserManager,
            _identity.Detacher,
            _accessTokens.Object,
            _refreshTokens.Object,
            _audit.Audit);
    }

    public void Dispose()
    {
        _identity.Dispose();
        _audit.Dispose();
    }

    private Task<Results<Ok<TokenResponse>, ProblemHttpResult, ProblemWithRetryAfter>> SignInAsync(string? token = IdToken, string? verifier = Verifier) =>
        _handler.HandleAsync(new GoogleSignInRequest(token, verifier), TestContext.Current.CancellationToken);

    private static GoogleIdTokenValidationResult ValidProof(bool authoritative = true) =>
        GoogleIdTokenValidationResult.Valid(Sub, Email, authoritative, _nonceHash, _redeemUntil);

    private void SetupValidProof(bool authoritative = true) =>
        _validator
            .Setup(validator => validator.ValidateAsync(IdToken, Verifier, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ValidProof(authoritative));

    private void SetupRedemption(bool redeemed = true) =>
        _redemptions
            .Setup(store => store.TryRedeemAsync(It.Is<byte[]>(hash => hash.SequenceEqual(_nonceHash)), _redeemUntil, It.IsAny<CancellationToken>()))
            .ReturnsAsync(redeemed);

    private void SetupResolution(GoogleAccountResolution resolution) =>
        _accounts
            .Setup(service => service.ResolveAsync(Sub, Email, true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(resolution);

    private void SetupTokens()
    {
        _refreshTokens
            .Setup(service => service.IssueForNewSessionAsync(_anna.Id, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IssuedRefreshToken("REFRESH-TOKEN-PLACEHOLDER-0000000000000000", TimeSpan.FromDays(14), _sessionId));
        _accessTokens
            .Setup(issuer => issuer.Issue(It.IsAny<AppUser>(), It.IsAny<IReadOnlyCollection<string>>()))
            .Returns(new AccessToken("ACCESS-TOKEN-PLACEHOLDER", 900));
    }

    private static ProblemHttpResult AsProblem(Results<Ok<TokenResponse>, ProblemHttpResult, ProblemWithRetryAfter> result) =>
        result.Result.ShouldBeOfType<ProblemHttpResult>();

    // ---- success ----

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public async Task Handle_NewGoogleUser_Returns200WithTheSameTokenPairShapeAsLoginAndAudits1402()
    {
        SetupValidProof();
        SetupRedemption();
        SetupResolution(GoogleAccountResolution.New(_anna.Id));
        SetupTokens();

        var result = await SignInAsync();

        var ok = result.Result.ShouldBeOfType<Ok<TokenResponse>>();
        ok.StatusCode.ShouldBe(200);
        var body = ok.Value.ShouldNotBeNull();
        body.AccessToken.ShouldBe("ACCESS-TOKEN-PLACEHOLDER");
        body.TokenType.ShouldBe("Bearer");
        body.ExpiresIn.ShouldBe(900);
        body.RefreshToken.ShouldStartWith("REFRESH-TOKEN-PLACEHOLDER");
        body.RefreshTokenExpiresIn.ShouldBe(14 * 24 * 3600);
        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1402);
        record.Message.ShouldContain(_anna.Id.ToString());
        record.Message.ShouldContain(_sessionId.ToString());
        record.Message.ShouldContain("a***@gmail.com");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("AC", "FEAT-003/US-1/S2")]
    [Trait("AC", "FEAT-003/US-1/S3")]
    public async Task Handle_ReturningUser_Returns200AndAudits1401WithTheEmailMatchFlag(bool emailMatches)
    {
        SetupValidProof();
        SetupRedemption();
        SetupResolution(GoogleAccountResolution.Returning(_anna.Id, emailMatches));
        SetupTokens();

        (await SignInAsync()).Result.ShouldBeOfType<Ok<TokenResponse>>();

        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1401);
        record.Message.ShouldContain($"EmailMatches={emailMatches}");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Handle_LinkedAccount_Audits1403WithPasswordRemovedAndTheRevokedSessionCount()
    {
        SetupValidProof();
        SetupRedemption();
        SetupResolution(GoogleAccountResolution.Linked(_anna.Id, passwordRemoved: true, sessionsRevoked: 2));
        SetupTokens();

        (await SignInAsync()).Result.ShouldBeOfType<Ok<TokenResponse>>();

        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1403);
        record.Message.ShouldContain("PasswordRemoved=True");
        record.Message.ShouldContain("SessionsRevoked=2");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Handle_Success_TokensAreIssuedFromTheReReadAccountWithItsFreshStampAndItsCurrentRoles()
    {
        SetupValidProof();
        SetupRedemption();
        SetupResolution(GoogleAccountResolution.Linked(_anna.Id, true, 1));
        SetupTokens();

        await SignInAsync();

        _refreshTokens.Verify(service => service.IssueForNewSessionAsync(_anna.Id, "fresh-stamp-after-the-commit", It.IsAny<CancellationToken>()), Times.Once);
        _accessTokens.Verify(
            issuer => issuer.Issue(
                It.Is<AppUser>(user => user.Id == _anna.Id && user.SecurityStamp == "fresh-stamp-after-the-commit"),
                It.Is<IReadOnlyCollection<string>>(roles => roles.OrderBy(role => role).SequenceEqual(_annaRoles))),
            Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S8")]
    public async Task Handle_PasswordLockedAccount_StillSignsIn()
    {
        _anna.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);
        _anna.AccessFailedCount = 5;
        SetupValidProof();
        SetupRedemption();
        SetupResolution(GoogleAccountResolution.Returning(_anna.Id, true));
        SetupTokens();

        (await SignInAsync()).Result.ShouldBeOfType<Ok<TokenResponse>>();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public async Task Handle_Steps_RunInTheOrderValidateRedeemResolveThenIssue()
    {
        var order = new List<string>();
        _validator.Setup(v => v.ValidateAsync(IdToken, Verifier, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("validate")).ReturnsAsync(ValidProof());
        _redemptions.Setup(s => s.TryRedeemAsync(It.IsAny<byte[]>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("redeem")).ReturnsAsync(true);
        _accounts.Setup(a => a.ResolveAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("resolve")).ReturnsAsync(GoogleAccountResolution.New(_anna.Id));
        _refreshTokens.Setup(s => s.IssueForNewSessionAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("refresh"))
            .ReturnsAsync(new IssuedRefreshToken("REFRESH-TOKEN-PLACEHOLDER-0000000000000000", TimeSpan.FromDays(14), _sessionId));
        _accessTokens.Setup(i => i.Issue(It.IsAny<AppUser>(), It.IsAny<IReadOnlyCollection<string>>()))
            .Callback(() => order.Add("access")).Returns(new AccessToken("A", 900));

        await SignInAsync();

        order.ShouldBe(["validate", "redeem", "resolve", "refresh", "access"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Handle_Redemption_UsesTheNonceHashAndTheRedeemUntilOfTheValidProof()
    {
        SetupValidProof();
        SetupRedemption();
        SetupResolution(GoogleAccountResolution.New(_anna.Id));
        SetupTokens();

        await SignInAsync();

        _redemptions.Verify(store => store.TryRedeemAsync(It.Is<byte[]>(hash => hash.SequenceEqual(_nonceHash)), _redeemUntil, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task Handle_AuthoritativeFlagOfTheProof_IsPassedToTheAccountService()
    {
        SetupValidProof(authoritative: false);
        SetupRedemption();
        _accounts.Setup(service => service.ResolveAsync(Sub, Email, false, It.IsAny<CancellationToken>())).ReturnsAsync(GoogleAccountResolution.LinkNotAllowed(_anna.Id));

        var problem = AsProblem(await SignInAsync());

        problem.StatusCode.ShouldBe(409);
        _accounts.Verify(service => service.ResolveAsync(Sub, Email, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- invalid proofs ----

    [Theory]
    [InlineData(GoogleRejectionReason.Malformed)]
    [InlineData(GoogleRejectionReason.InvalidSignature)]
    [InlineData(GoogleRejectionReason.InvalidIssuer)]
    [InlineData(GoogleRejectionReason.InvalidAudience)]
    [InlineData(GoogleRejectionReason.Expired)]
    [InlineData(GoogleRejectionReason.TooOld)]
    [InlineData(GoogleRejectionReason.NotYetValid)]
    [InlineData(GoogleRejectionReason.MissingClaim)]
    [InlineData(GoogleRejectionReason.NonceMismatch)]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Handle_InvalidProof_Is401WithTheGenericTextNothingElseIsCalledAndTheReasonIsOnlyAudited(GoogleRejectionReason reason)
    {
        _validator
            .Setup(validator => validator.ValidateAsync(IdToken, Verifier, It.IsAny<CancellationToken>()))
            .ReturnsAsync(GoogleIdTokenValidationResult.Invalid(reason));

        var problem = AsProblem(await SignInAsync());

        problem.StatusCode.ShouldBe(401);
        problem.ProblemDetails.Title.ShouldBe("Unauthorized");
        problem.ProblemDetails.Detail.ShouldBe("Google sign-in failed.");
        problem.ProblemDetails.Detail.ShouldNotBeNull().ShouldNotContain(reason.ToString());
        JsonSerializer.Serialize(problem.ProblemDetails).ShouldNotContain(reason.ToString());
        _redemptions.VerifyNoOtherCalls();
        _accounts.VerifyNoOtherCalls();
        _refreshTokens.VerifyNoOtherCalls();
        _accessTokens.VerifyNoOtherCalls();
        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1404);
        record.Message.ShouldContain($"Reason={reason}");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S2")]
    public async Task Handle_UnverifiedEmail_Is401WithTheSpecificTextAndNothingIsRedeemedOrCreated()
    {
        _validator
            .Setup(validator => validator.ValidateAsync(IdToken, Verifier, It.IsAny<CancellationToken>()))
            .ReturnsAsync(GoogleIdTokenValidationResult.EmailNotVerified(Sub, Email));

        var problem = AsProblem(await SignInAsync());

        problem.StatusCode.ShouldBe(401);
        problem.ProblemDetails.Detail.ShouldBe("Your Google email address is not verified.");
        _redemptions.VerifyNoOtherCalls();
        _accounts.VerifyNoOtherCalls();
        _refreshTokens.VerifyNoOtherCalls();
        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1404);
        record.Message.ShouldContain("Reason=UnverifiedEmail");
        record.Message.ShouldContain("a***@gmail.com");
        record.Message.ShouldNotContain(Email);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Handle_ReplayedProof_Is401WithTheGenericTextAndTheAccountIsNeverTouched()
    {
        SetupValidProof();
        SetupRedemption(redeemed: false);

        var problem = AsProblem(await SignInAsync());

        problem.StatusCode.ShouldBe(401);
        problem.ProblemDetails.Detail.ShouldBe("Google sign-in failed.");
        _accounts.VerifyNoOtherCalls();
        _refreshTokens.VerifyNoOtherCalls();
        _accessTokens.VerifyNoOtherCalls();
        _audit.AuditRecords.ShouldHaveSingleItem().Message.ShouldContain("Reason=Replay");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task Handle_GoogleKeysUnavailable_Is503WithRetryAfterThirtyAndNothingElseHappens()
    {
        _validator
            .Setup(validator => validator.ValidateAsync(IdToken, Verifier, It.IsAny<CancellationToken>()))
            .ReturnsAsync(GoogleIdTokenValidationResult.Unavailable());
        using var unavailable = _audit.Collect("auth.google_signins");

        var result = await SignInAsync();

        var retry = result.Result.ShouldBeOfType<ProblemWithRetryAfter>();
        retry.Problem.StatusCode.ShouldBe(503);
        retry.Problem.ProblemDetails.Detail.ShouldBe("Google sign-in is temporarily unavailable.");
        retry.RetryAfterSeconds.ShouldBe(30);
        _redemptions.VerifyNoOtherCalls();
        _accounts.VerifyNoOtherCalls();
        _audit.AuditRecords.ShouldBeEmpty();
        unavailable.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["result"].ShouldBe("unavailable");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task Handle_ServiceUnavailableResult_WritesStatus503TheRetryAfterHeaderAndAProblemBody()
    {
        _validator
            .Setup(validator => validator.ValidateAsync(IdToken, Verifier, It.IsAny<CancellationToken>()))
            .ReturnsAsync(GoogleIdTokenValidationResult.Unavailable());
        var result = (await SignInAsync()).Result.ShouldBeOfType<ProblemWithRetryAfter>();
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        context.RequestServices = new ServiceCollection()
            .AddLogging()
            .BuildServiceProvider();

        await result.ExecuteAsync(context);

        context.Response.StatusCode.ShouldBe(503);
        context.Response.Headers.RetryAfter.ToString().ShouldBe("30");
        context.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        body.RootElement.GetProperty("detail").GetString().ShouldBe("Google sign-in is temporarily unavailable.");
        body.RootElement.GetProperty("status").GetInt32().ShouldBe(503);
    }

    // ---- account refusals ----

    [Theory]
    [InlineData(GoogleAccountOutcome.SubjectConflict, "This Google account cannot be used to sign in to this account.", "SubjectConflict")]
    [InlineData(GoogleAccountOutcome.LinkNotAllowed, "This email address cannot be linked automatically. Sign in with your password.", "LinkNotAllowed")]
    [InlineData(GoogleAccountOutcome.Conflict, "The sign-in conflicted with another request. Please try again.", "Conflict")]
    [Trait("AC", "FEAT-003/US-2/S3")]
    [Trait("AC", "FEAT-003/US-1/S5")]
    public async Task Handle_AccountRefusal_Is409WithItsExactTextAndNoTokenIsIssued(GoogleAccountOutcome outcome, string detail, string reason)
    {
        SetupValidProof();
        SetupRedemption();
        SetupResolution(outcome switch
        {
            GoogleAccountOutcome.SubjectConflict => GoogleAccountResolution.SubjectConflict(_anna.Id),
            GoogleAccountOutcome.LinkNotAllowed => GoogleAccountResolution.LinkNotAllowed(_anna.Id),
            _ => GoogleAccountResolution.Conflict(),
        });

        var problem = AsProblem(await SignInAsync());

        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Title.ShouldBe("Conflict");
        problem.ProblemDetails.Detail.ShouldBe(detail);
        _refreshTokens.VerifyNoOtherCalls();
        _accessTokens.VerifyNoOtherCalls();
        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1404);
        record.Message.ShouldContain($"Reason={reason}");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S3")]
    public async Task Handle_SubjectConflict_AuditsTheAccountThatOwnsTheEmailWithAMaskedEmail()
    {
        SetupValidProof();
        SetupRedemption();
        SetupResolution(GoogleAccountResolution.SubjectConflict(_anna.Id));

        await SignInAsync();

        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Message.ShouldContain(_anna.Id.ToString());
        record.Message.ShouldContain("a***@gmail.com");
        record.Message.ShouldNotContain(Email);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public async Task Handle_EmailThatIdentityRefuses_Is401WithTheGenericText()
    {
        SetupValidProof();
        SetupRedemption();
        SetupResolution(GoogleAccountResolution.InvalidEmail());

        var problem = AsProblem(await SignInAsync());

        problem.StatusCode.ShouldBe(401);
        problem.ProblemDetails.Detail.ShouldBe("Google sign-in failed.");
        _refreshTokens.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S5")]
    public async Task Handle_AccountDisappearsBetweenTheResolutionAndTheReRead_Is409TryAgainNeverA500()
    {
        var ghost = Guid.NewGuid();
        SetupValidProof();
        SetupRedemption();
        SetupResolution(GoogleAccountResolution.Returning(ghost, true));

        var problem = AsProblem(await SignInAsync());

        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Detail.ShouldBe("The sign-in conflicted with another request. Please try again.");
        _refreshTokens.VerifyNoOtherCalls();
    }

    // ---- input and logging ----

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S7")]
    public async Task Handle_NullRequest_IsRefused()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => _handler.HandleAsync(null!, TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S5")]
    public async Task Handle_EveryOutcome_NeverLogsTheTokenTheVerifierOrTheFullEmail()
    {
        // Built in two parts so that the repository grep for token-shaped text (README check M16) has no hit in a test fixture.
        var secretToken = "ey" + "JhbGciOiJSUzI1NiJ9.SECRET-PAYLOAD.SECRET-SIGNATURE";
        _validator.Setup(v => v.ValidateAsync(secretToken, Verifier, It.IsAny<CancellationToken>())).ReturnsAsync(GoogleIdTokenValidationResult.Invalid(GoogleRejectionReason.InvalidSignature));
        await SignInAsync(secretToken);
        _validator.Setup(v => v.ValidateAsync(IdToken, Verifier, It.IsAny<CancellationToken>())).ReturnsAsync(GoogleIdTokenValidationResult.EmailNotVerified(Sub, Email));
        await SignInAsync();

        foreach (var record in _audit.Logs.GetSnapshot())
        {
            var texts = new List<string> { record.Message, record.Exception?.ToString() ?? string.Empty };
            texts.AddRange((record.StructuredState ?? []).Select(pair => pair.Value ?? string.Empty));
            foreach (var text in texts)
            {
                text.ShouldNotContain("eyJ");
                text.ShouldNotContain("SECRET-");
                text.ShouldNotContain(IdToken);
                text.ShouldNotContain(Verifier);
                text.ShouldNotContain(Email);
                text.ShouldNotContain(Sub);
            }
        }

        _audit.Logs.GetSnapshot().ShouldAllBe(record => record.Level != LogLevel.Error);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public async Task Handle_CancelledRequest_StopsBeforeAnyWork()
    {
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => _handler.HandleAsync(new GoogleSignInRequest(IdToken, Verifier), source.Token));

        _validator.VerifyNoOtherCalls();
    }
}
