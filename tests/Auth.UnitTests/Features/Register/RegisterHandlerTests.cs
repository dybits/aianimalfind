using System.Text.Json;
using Auth.Api.Features.Register;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Features.Register;

public sealed class RegisterHandlerTests : IDisposable
{
    private const string Password = "Sunny-Meadow-42";
    private static readonly DateTimeOffset _now = new(2026, 10, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly AuditHarness _audit = new();
    private readonly TestIdentity _identity;
    private readonly Mock<IUniqueConstraintDetector> _constraints = new();
    private readonly FakeLogger<RegisterHandler> _logger = new();
    private readonly Mock<IEmailVerificationService> _verification = new(MockBehavior.Strict);
    private readonly RegisterHandler _handler;

    public RegisterHandlerTests()
    {
        _verification.Setup(v => v.IssueAsync(It.IsAny<Guid>(), EmailVerificationOrigin.Registration, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailVerificationIssueResult(EmailVerificationIssueStatus.Sent));
        _identity = TestIdentity.Create(loggerFactory: _audit.LoggerFactory);
        _handler = new RegisterHandler(_identity.UserManager, _identity.Transactions, _constraints.Object, new FakeTimeProvider(_now), _audit.Audit, _logger, _verification.Object, TestRemoval.Off());
    }

    public void Dispose()
    {
        _identity.Dispose();
        _audit.Dispose();
    }

    private Task<Microsoft.AspNetCore.Http.HttpResults.Results<Created<RegisterResponse>, ValidationProblem, ProblemHttpResult>> RegisterAsync(string? email, string? password = Password) =>
        _handler.HandleAsync(new RegisterRequest(email, password), TestContext.Current.CancellationToken);

    [Fact]
    [Trait("AC", "US-4/S1")]
    public async Task Handle_NewAccount_Returns201WithIdEmailAndRoleUser()
    {
        var result = await RegisterAsync("anna.k@example.com");

        var created = result.Result.ShouldBeOfType<Created<RegisterResponse>>();
        created.StatusCode.ShouldBe(201);
        created.Location.ShouldBeNull();
        var body = created.Value.ShouldNotBeNull();
        body.Id.ShouldNotBe(Guid.Empty);
        body.Email.ShouldBe("anna.k@example.com");
        body.Roles.ShouldBe(["User"]);
        body.CreatedAt.ShouldBe(_now);
        _identity.Store.Users.ShouldHaveSingleItem().Id.ShouldBe(body.Id);
    }

    [Fact]
    [Trait("AC", "US-4/S1")]
    public async Task Handle_NewAccount_BodyHasNoPasswordHashOrToken()
    {
        var result = await RegisterAsync("anna.k@example.com");

        var body = result.Result.ShouldBeOfType<Created<RegisterResponse>>().Value.ShouldNotBeNull();
        typeof(RegisterResponse).GetProperties().Select(property => property.Name).ShouldBe(["Id", "Email", "Roles", "CreatedAt", "VerificationEmail"], ignoreOrder: true);
        var json = JsonSerializer.Serialize(body, JsonSerializerOptions.Web);
        json.ShouldNotContain(Password);
        json.ShouldNotContain(_identity.Store.Users.Single().PasswordHash!);
        json.ShouldNotContain("token", Case.Insensitive);
        json.ShouldNotContain("hash", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "US-4/S1")]
    public async Task Handle_NewAccount_StoresOnlyAHashOfThePassword()
    {
        await RegisterAsync("anna.k@example.com");

        var stored = _identity.Store.Users.Single().PasswordHash.ShouldNotBeNull();
        stored.ShouldNotBe(Password);
        stored.ShouldNotContain(Password);
        stored.Length.ShouldBeGreaterThan(Password.Length);
    }

    [Fact]
    [Trait("AC", "US-4/S2")]
    public async Task Handle_EmailWithMixedCaseAndSpaces_IsStoredAndReturnedNormalised()
    {
        var result = await RegisterAsync("  Anna.K@Example.COM ");

        result.Result.ShouldBeOfType<Created<RegisterResponse>>().Value!.Email.ShouldBe("anna.k@example.com");
        var user = _identity.Store.Users.Single();
        user.Email.ShouldBe("anna.k@example.com");
        user.UserName.ShouldBe("anna.k@example.com");
        user.NormalizedEmail.ShouldBe("ANNA.K@EXAMPLE.COM");
    }

    [Fact]
    [Trait("AC", "US-4/S3")]
    public async Task Handle_SameEmailInAnotherCase_Returns409AndCreatesNoSecondAccount()
    {
        await RegisterAsync("anna.k@example.com");

        var result = await RegisterAsync("ANNA.K@example.com");

        var problem = result.Result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/email-taken");
        problem.ProblemDetails.Detail.ShouldBe("An account with this email already exists.");
        _identity.Store.Users.Count.ShouldBe(1);
        _audit.AuditRecords.Select(record => record.Id.Id).ShouldBe([1001, 1002]);
    }


    [Fact]
    [Trait("AC", "US-4/S3")]
    public async Task Handle_FullWidthVariantOfARegisteredEmail_Returns409AndCreatesNoSecondAccount()
    {
        await RegisterAsync("anna.k@example.com");

        var result = await RegisterAsync("\uFF41nna.k@example.com");

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(409);
        _identity.Store.Users.ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "US-4/S2")]
    public async Task Handle_FullWidthEmail_IsStoredInItsNormalisedForm()
    {
        var result = await RegisterAsync("\uFF21nna.K\uFF20Example.com");

        result.Result.ShouldBeOfType<Created<RegisterResponse>>().Value!.Email.ShouldBe("anna.k@example.com");
        _identity.Store.Users.Single().NormalizedEmail.ShouldBe("ANNA.K@EXAMPLE.COM");
    }
    [Fact]
    [Trait("AC", "US-4/S3")]
    public async Task Handle_UniqueIndexViolationInARace_Returns409()
    {
        var failure = new DbUpdateException("duplicate", new InvalidOperationException("sql 2601"));
        _identity.Store.CreateFailure = failure;
        _constraints.Setup(detector => detector.IsUniqueViolation(failure)).Returns(true);

        var result = await RegisterAsync("anna.k@example.com");

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(409);
        _audit.AuditRecords.ShouldHaveSingleItem().Id.Id.ShouldBe(1002);
    }

    [Fact]
    [Trait("AC", "US-4/S3")]
    public async Task Handle_OtherDatabaseFailure_IsNotSwallowed()
    {
        var failure = new DbUpdateException("timeout", new TimeoutException());
        _identity.Store.CreateFailure = failure;
        _constraints.Setup(detector => detector.IsUniqueViolation(failure)).Returns(false);

        await Should.ThrowAsync<DbUpdateException>(() => RegisterAsync("anna.k@example.com"));
    }

    [Theory]
    [InlineData("Short1")]
    [InlineData("onlyletternodigit")]
    [InlineData("1234567890123")]
    [Trait("AC", "US-4/S4")]
    public async Task Handle_PasswordBreaksTheIdentityPolicy_Returns400OnThePasswordFieldAndCreatesNothing(string password)
    {
        var result = await RegisterAsync("anna.k@example.com", password);

        var problem = result.Result.ShouldBeOfType<ValidationProblem>();
        problem.ProblemDetails.Errors.Keys.ShouldBe(["password"]);
        _identity.Store.Users.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public async Task Handle_PasswordEqualToTheEmail_Returns400OnThePasswordField()
    {
        var result = await RegisterAsync("anna.k@example.com", "anna.k@example.com");

        result.Result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors.Keys.ShouldBe(["password"]);
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public async Task Handle_EmailRejectedByIdentity_Returns400OnTheEmailField()
    {
        var result = await RegisterAsync("not-an-email");

        result.Result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors.Keys.ShouldBe(["email"]);
        _identity.Store.Users.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-4/S7")]
    public async Task Handle_BodyRequestingTheAdminRole_IgnoresItAndAssignsOnlyUser()
    {
        var request = JsonSerializer.Deserialize<RegisterRequest>(
            """{"email":"mallory@example.com","password":"Sunny-Meadow-42","role":"Admin","roles":["Admin","Moderator"]}""",
            JsonSerializerOptions.Web).ShouldNotBeNull();

        var result = await _handler.HandleAsync(request, TestContext.Current.CancellationToken);

        result.Result.ShouldBeOfType<Created<RegisterResponse>>().Value!.Roles.ShouldBe(["User"]);
        var user = _identity.Store.Users.Single();
        _identity.Store.RolesOf(user.Id).ShouldBe(["User"]);
    }

    [Fact]
    [Trait("AC", "US-9/S2")]
    public async Task Handle_NewAccount_HasExactlyTheRoleUser()
    {
        await RegisterAsync("anna.k@example.com");
        await RegisterAsync("ben@example.com");

        foreach (var user in _identity.Store.Users)
        {
            _identity.Store.RolesOf(user.Id).ShouldBe(["User"]);
        }
    }

    [Fact]
    [Trait("AC", "US-9/S3")]
    public async Task Handle_RoleCannotBeAssigned_RollsTheRegistrationBackAndReturns500WithoutDetails()
    {
        _identity.Store.AddToRoleFailure = new InvalidOperationException("Role 'USER' does not exist.");

        var result = await RegisterAsync("anna.k@example.com");

        var problem = result.Result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(500);
        problem.ProblemDetails.Detail.ShouldBeNull();
        _identity.Store.Users.ShouldBeEmpty();
        _logger.Collector.GetSnapshot().ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Error);
    }

    [Fact]
    [Trait("AC", "US-4/S1")]
    public async Task Handle_DatabaseFailureWhileAssigningTheRole_PropagatesAndLeavesNoAccountBehind()
    {
        var failure = new DbUpdateException("connection lost", new TimeoutException());
        _identity.Store.AddToRoleFailure = failure;
        _constraints.Setup(detector => detector.IsUniqueViolation(failure)).Returns(false);

        await Should.ThrowAsync<DbUpdateException>(() => RegisterAsync("anna.k@example.com"));

        _identity.Store.Users.ShouldBeEmpty();
        _audit.AuditRecords.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-4/S1")]
    public async Task Handle_EmailIsNotBlockedAfterARolledBackRegistration()
    {
        _identity.Store.AddToRoleFailure = new DbUpdateException("connection lost", new TimeoutException());
        await Should.ThrowAsync<DbUpdateException>(() => RegisterAsync("anna.k@example.com"));
        _identity.Store.AddToRoleFailure = null;

        var retry = await RegisterAsync("anna.k@example.com");

        retry.Result.ShouldBeOfType<Created<RegisterResponse>>();
        _identity.Store.Users.ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "US-4/S1")]
    public async Task Handle_Registration_RunsAsOneTransactionPerRequest()
    {
        await RegisterAsync("anna.k@example.com");
        await RegisterAsync("ben@example.com");

        _identity.Transactions.Runs.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "BR-11")]
    public async Task Handle_NewAccount_WritesTheRegistrationAuditEventWithAMaskedEmail()
    {
        await RegisterAsync("anna.k@example.com");

        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1001);
        record.Message.ShouldContain("a***@example.com");
        record.Message.ShouldNotContain("anna.k@example.com");
        record.Message.ShouldNotContain(Password);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S6")]
    public async Task Handle_EmailOfAGoogleCreatedAccountWithoutPassword_Returns409AndChangesNothing()
    {
        var googleUser = new AppUser
        {
            UserName = "anna.k@gmail.com",
            Email = "anna.k@gmail.com",
            EmailConfirmed = true,
            CreatedAt = _now,
        };
        (await _identity.UserManager.CreateAsync(googleUser)).Succeeded.ShouldBeTrue();

        var result = await RegisterAsync("Anna.K@Gmail.com");

        var problem = result.Result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Detail.ShouldBe("An account with this email already exists.");
        var stored = _identity.Store.Users.ShouldHaveSingleItem();
        stored.PasswordHash.ShouldBeNull();
        stored.Id.ShouldBe(googleUser.Id);
    }
}
