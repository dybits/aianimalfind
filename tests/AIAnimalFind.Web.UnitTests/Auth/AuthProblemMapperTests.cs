using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.UnitTests.Auth;

public sealed class AuthProblemMapperTests
{
    private static AuthFlow Flow(bool register) => register ? AuthFlow.Register : AuthFlow.Login;

    private static Dictionary<string, string[]> Errors(params (string Field, string Message)[] entries) =>
        entries.ToDictionary(e => e.Field, e => new[] { e.Message });

    [Theory]
    [Trait("AC", "FEAT-004/US-1/S4")]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData("email", "Email is required.", "Enter your email address.")]
    [InlineData("email", "Email must be at most 254 characters.", "Email must be at most 254 characters.")]
    [InlineData("email", "Email must be a valid email address.", "Enter a valid email address.")]
    [InlineData("email", "Something Auth invented.", "Enter a valid email address.")]
    [InlineData("password", "Password is required.", "Enter your password.")]
    [InlineData("password", "Password must be at least 10 characters.", "Password must be at least 10 characters.")]
    [InlineData("password", "Password must be at most 128 characters.", "Password must be at most 128 characters.")]
    [InlineData("password", "Password must contain at least one letter.", "Password needs at least one letter.")]
    [InlineData("password", "Password must contain at least one digit.", "Password needs at least one digit.")]
    [InlineData("password", "Password must not be the same as the email address.", "Password must not be the same as your email.")]
    [InlineData("password", "Something Auth invented.", "Enter a valid password.")]
    public void Map_Register400WithFieldError_ShowsWebsOwnMessageOnThatField(string field, string authMessage, string expected)
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Register, 400, Errors((field, authMessage)));

        failure.Kind.ShouldBe(AuthFailureKind.Validation);
        failure.Summary.ShouldBeNull();
        failure.FieldErrors.ShouldContainKeyAndValue(field, expected);
        failure.FieldErrors.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S4")]
    public void Map_400WithBothKnownFields_MapsBoth()
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Register, 400, Errors(("email", "Email is required."), ("password", "Password is required.")));

        failure.FieldErrors.Count.ShouldBe(2);
        failure.Summary.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S4")]
    public void Map_400WithUnknownFieldAndKnownField_AddsSummary()
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Register, 400, Errors(("email", "Email is required."), ("nickname", "Bad nickname text.")));

        failure.FieldErrors.ShouldContainKeyAndValue("email", UiText.EmailRequired);
        failure.Summary.ShouldBe("We could not read your request. Please try again.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S4")]
    public void Map_400WithOnlyUnknownField_ShowsSummaryOnly()
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Login, 400, Errors(("nickname", "Bad nickname text.")));

        failure.FieldErrors.ShouldBeEmpty();
        failure.Summary.ShouldBe("We could not read your request. Please try again.");
        failure.Summary!.ShouldNotContain("nickname");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData(true)]
    [InlineData(false)]
    public void Map_400WithoutFieldErrors_ShowsCouldNotRead(bool register)
    {
        AuthProblemMapper.Map(Flow(register), 400).Summary.ShouldBe("We could not read your request. Please try again.");
        AuthProblemMapper.Map(Flow(register), 400, new Dictionary<string, string[]>()).Summary.ShouldBe("We could not read your request. Please try again.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S2")]
    [Trait("AC", "FEAT-004/US-7/S1")]
    public void Map_Login401_IsAlwaysTheSameInvalidCredentialsMessage()
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Login, 401);

        failure.Kind.ShouldBe(AuthFailureKind.InvalidCredentials);
        failure.Summary.ShouldBe("Invalid email or password.");
        failure.FieldErrors.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S5")]
    [Trait("AC", "FEAT-004/US-7/S1")]
    public void Map_Register409_IsTheDuplicateMessage()
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Register, 409);

        failure.Kind.ShouldBe(AuthFailureKind.Conflict);
        failure.Summary.ShouldBe("An account with this email already exists.");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData(true, 413)]
    [InlineData(true, 415)]
    [InlineData(false, 413)]
    [InlineData(false, 415)]
    public void Map_413And415_AskForReload(bool register, int status)
    {
        AuthProblemMapper.Map(Flow(register), status).Summary.ShouldBe("Something went wrong. Please reload the page and try again.");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-1/S6")]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData(1800, "Too many sign-up attempts. Try again in 30 minutes.")]
    [InlineData(45, "Too many sign-up attempts. Try again in 45 seconds.")]
    public void Map_Register429WithRetryAfter_UsesSignUpWording(int seconds, string expected)
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Register, 429, retryAfter: TimeSpan.FromSeconds(seconds));

        failure.Kind.ShouldBe(AuthFailureKind.Throttled);
        failure.Summary.ShouldBe(expected);
        failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(seconds));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S5")]
    [Trait("AC", "FEAT-004/US-7/S1")]
    public void Map_Login429WithRetryAfter_UsesGenericWording()
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Login, 429, retryAfter: TimeSpan.FromSeconds(45));

        failure.Summary.ShouldBe("Too many attempts. Try again in 45 seconds.");
        failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(45));
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData(true)]
    [InlineData(false)]
    public void Map_429WithoutRetryAfter_AsksToWaitAMinute(bool register)
    {
        var failure = AuthProblemMapper.Map(Flow(register), 429);

        failure.Summary.ShouldBe("Too many attempts. Please wait a minute and try again.");
        failure.RetryAfter.ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S7")]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData(null)]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public void Map_ServerErrorOrNoAnswer_IsTemporarilyUnavailable(int? status)
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Login, status);

        failure.Kind.ShouldBe(AuthFailureKind.Unavailable);
        failure.Summary.ShouldBe("Sign-in is temporarily unavailable. Please try again in a moment.");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S2")]
    [InlineData(true, 401)]
    [InlineData(false, 409)]
    [InlineData(false, 403)]
    [InlineData(true, 404)]
    [InlineData(false, 302)]
    public void Map_UnexpectedStatus_IsTreatedAsUnavailableNotShownRaw(bool register, int status)
    {
        var failure = AuthProblemMapper.Map(Flow(register), status);

        failure.Kind.ShouldBe(AuthFailureKind.Unavailable);
        failure.Summary.ShouldBe(UiText.Unavailable);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S2")]
    public void Map_AuthWordingInFieldErrors_NeverAppearsInTheOutput()
    {
        const string secret = "Internal detail: SQL timeout at dbo.AspNetUsers trace 00-abc";

        var failure = AuthProblemMapper.Map(AuthFlow.Register, 400, Errors(("email", secret), ("password", secret), ("other", secret)));

        var texts = failure.FieldErrors.Values.Append(failure.Summary ?? string.Empty);
        texts.ShouldAllBe(text => !text.Contains("SQL", StringComparison.Ordinal) && !text.Contains("trace", StringComparison.Ordinal) && !text.Contains("dbo", StringComparison.Ordinal));
    }
}
