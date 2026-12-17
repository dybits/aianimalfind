using Auth.Api.Features.Register;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Qa;

/// <summary>
/// QA iteration 1 (PR B): the password and email boundaries and Unicode input, driven through the real registration and
/// login handlers over real ASP.NET Core Identity (in-memory store). Complements the validator tests, which only look
/// at the request validator.
/// </summary>
public sealed class CredentialBoundaryAndUnicodeTests : IDisposable
{
    private readonly LoginFixture _login = new();
    private readonly RegisterHandler _register;

    public CredentialBoundaryAndUnicodeTests()
    {
        _register = new RegisterHandler(
            _login.Identity.UserManager,
            _login.Identity.Transactions,
            new Mock<IUniqueConstraintDetector>().Object,
            new FakeTimeProvider(LoginFixture.Now),
            _login.Audit.Audit,
            new FakeLogger<RegisterHandler>(),
            Mock.Of<Auth.Infrastructure.EmailVerification.IEmailVerificationService>(service =>
                service.IssueAsync(It.IsAny<Guid>(), Auth.Infrastructure.EmailVerification.EmailVerificationOrigin.Registration, It.IsAny<CancellationToken>()) == Task.FromResult(new Auth.Infrastructure.EmailVerification.EmailVerificationIssueResult(Auth.Infrastructure.EmailVerification.EmailVerificationIssueStatus.Sent))),
            Auth.UnitTests.TestSupport.TestRemoval.Off());
        _login.AllowSessionCreation();
    }

    public void Dispose() => _login.Dispose();

    private async Task<int> RegisterStatusAsync(string? email, string? password)
    {
        var result = await _register.HandleAsync(new RegisterRequest(email, password), TestContext.Current.CancellationToken);
        return result.Result switch
        {
            Created<RegisterResponse> created => created.StatusCode,
            ValidationProblem validation => validation.StatusCode,
            ProblemHttpResult problem => problem.StatusCode,
            _ => throw new InvalidOperationException("Unexpected result type."),
        };
    }

    private async Task<bool> CanLogInAsync(string email, string password) =>
        (await _login.LoginAsync(email, password)).Result is Ok<Auth.Api.Features.Login.TokenResponse>;

    private static string Pad(string seed, int length) =>
        string.Concat(Enumerable.Repeat(seed, length)).Substring(0, length);

    [Theory]
    [InlineData(9, 400)]
    [InlineData(10, 201)]
    [InlineData(128, 201)]
    [InlineData(129, 400)]
    [Trait("AC", "US-4/S4")]
    public async Task Register_PasswordLengthBoundary_IsTenToOneHundredTwentyEightCharacters(int length, int expectedStatus)
    {
        // Letters outside ASCII plus one digit: the letter rule is "any Unicode letter".
        var password = Pad("ж", length - 1) + "1";

        (await RegisterStatusAsync("anna.k@example.com", password)).ShouldBe(expectedStatus);
        _login.Identity.Store.Users.Count.ShouldBe(expectedStatus == 201 ? 1 : 0);
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    [Trait("AC", "US-5/S1")]
    public async Task Register_Then_Login_PasswordOfMaximumLengthWithUnicodeLettersRoundTrips()
    {
        var password = Pad("ж", 127) + "1";
        (await RegisterStatusAsync("anna.k@example.com", password)).ShouldBe(201);

        (await CanLogInAsync("anna.k@example.com", password)).ShouldBeTrue();
        (await CanLogInAsync("anna.k@example.com", password[..^1] + "2")).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    [Trait("AC", "US-5/S1")]
    public async Task Register_Then_Login_PasswordWithSpacesAndEmojiIsKeptExactly()
    {
        const string Password = "  my \U0001F415 password 42  ";
        (await RegisterStatusAsync("anna.k@example.com", Password)).ShouldBe(201);

        (await CanLogInAsync("anna.k@example.com", Password)).ShouldBeTrue();
        (await CanLogInAsync("anna.k@example.com", Password.Trim())).ShouldBeFalse();
    }

    [Theory]
    [InlineData("lettersonly٣٣٣٣٣")]
    [InlineData("lettersonly１２３４５")]
    [InlineData("²³¹lettersonly")]
    [Trait("AC", "US-4/S4")]
    public async Task Register_PasswordWithOnlyNonAsciiDigits_IsRejected(string password)
    {
        (await RegisterStatusAsync("anna.k@example.com", password)).ShouldBe(400);
    }

    [Theory]
    [InlineData("АННА@Example.com", "анна@example.com")]
    [InlineData("ÉMILE@Example.com", "émile@example.com")]
    [Trait("AC", "US-4/S3")]
    public async Task Register_UnicodeEmailsDifferingOnlyInCase_AreTheSameAccount(string first, string second)
    {
        (await RegisterStatusAsync(first, "Sunny-Meadow-42")).ShouldBe(201);

        (await RegisterStatusAsync(second, "Sunny-Meadow-42")).ShouldBe(409);
        _login.Identity.Store.Users.Count.ShouldBe(1);
        _login.Identity.Store.Users.Single().Email.ShouldBe(second);
    }

    [Fact]
    [Trait("AC", "US-4/S2")]
    [Trait("AC", "US-5/S1")]
    public async Task Register_Then_Login_EmailInAnyCaseAndPaddedWithUnicodeWhitespace_ReachesTheSameAccount()
    {
        (await RegisterStatusAsync(" \tAnna.K@Example.COM ", "Sunny-Meadow-42")).ShouldBe(201);

        _login.Identity.Store.Users.Single().Email.ShouldBe("anna.k@example.com");
        (await CanLogInAsync("ANNA.K@EXAMPLE.COM", "Sunny-Meadow-42")).ShouldBeTrue();
        (await CanLogInAsync(" anna.k@example.com ", "Sunny-Meadow-42")).ShouldBeTrue();
    }

    [Theory]
    [InlineData("anna.k@example.com\u0000")]
    [InlineData("anna.k@exa\tmple.com")]
    [InlineData("anna\nk@example.com")]
    [InlineData("anna.k@example.com,ben@example.com")]
    [InlineData("anna.k@example.com;ben@example.com")]
    [InlineData("<anna.k@example.com>")]
    [Trait("AC", "US-4/S4")]
    public void Validate_EmailsWithControlCharactersOrLists_AreRejected(string email)
    {
        var validator = new RegisterRequestValidator();

        var errors = validator.Validate(new RegisterRequest(email, "Sunny-Meadow-42")).Errors;

        errors.Select(error => error.PropertyName).Distinct().ShouldBe([nameof(RegisterRequest.Email)]);
    }

    [Theory]
    [InlineData("анна@example.com")]
    [InlineData("émile@example.com")]
    [Trait("AC", "US-4/S1")]
    public void Validate_EmailWithLettersOutsideAscii_IsAccepted(string email)
    {
        var validator = new RegisterRequestValidator();

        validator.Validate(new RegisterRequest(email, "Sunny-Meadow-42")).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task Login_UnicodeEmailThatDoesNotExist_GivesTheSameGenericAnswerAsAWrongPassword()
    {
        await RegisterStatusAsync("anna.k@example.com", "Sunny-Meadow-42");

        var unknown = await _login.LoginAsync("анна@example.com", "Sunny-Meadow-42");
        var wrong = await _login.LoginAsync("anna.k@example.com", "Wrong-Password-1");

        var unknownProblem = unknown.Result.ShouldBeOfType<ProblemHttpResult>();
        var wrongProblem = wrong.Result.ShouldBeOfType<ProblemHttpResult>();
        unknownProblem.StatusCode.ShouldBe(401);
        unknownProblem.ProblemDetails.Detail.ShouldBe(wrongProblem.ProblemDetails.Detail);
        unknownProblem.ProblemDetails.Detail.ShouldBe("Invalid email or password.");
    }
}
