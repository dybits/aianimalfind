using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>The Google rows of the error table (design section 3.4, US-3 and US-7).</summary>
public sealed class GoogleProblemMapperTests
{
    [Fact]
    [Trait("AC", "FEAT-004/US-3/S5")]
    public void Map_Google401WithTheNotVerifiedFlag_ExplainsTheEmailIsNotVerified()
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Google, 401, googleEmailNotVerified: true);

        failure.Kind.ShouldBe(AuthFailureKind.GoogleUnverified);
        failure.Summary.ShouldBe("Google says your email address is not verified. Verify it with Google and try again.");
        failure.FieldErrors.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S6")]
    public void Map_Google401Otherwise_IsTheGenericFailure()
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Google, 401);

        failure.Kind.ShouldBe(AuthFailureKind.GoogleRejected);
        failure.Summary.ShouldBe("Google sign-in failed. Please try again.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S9")]
    public void Map_Google404_SaysGoogleIsNotAvailable()
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Google, 404);

        failure.Kind.ShouldBe(AuthFailureKind.GoogleDisabled);
        failure.Summary.ShouldBe("Google sign-in is not available right now.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S7")]
    public void Map_Google409_ShowsTheConflictTextWithoutAccountDetails()
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Google, 409);

        failure.Kind.ShouldBe(AuthFailureKind.Conflict);
        failure.Summary.ShouldBe("We could not sign you in with this Google account. Try again, or contact support if it keeps happening.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S8")]
    public void Map_Google503_KeepsThePasswordFormInView()
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Google, 503, retryAfter: TimeSpan.FromSeconds(30));

        failure.Kind.ShouldBe(AuthFailureKind.GoogleUnavailable);
        failure.Summary.ShouldBe("Google sign-in is temporarily unavailable. You can still sign in with your email and password.");
        failure.RetryAfter.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S10")]
    public void Map_Google429WithRetryAfter_IsTheSameWaitMessageAsTheLogin()
    {
        var google = AuthProblemMapper.Map(AuthFlow.Google, 429, retryAfter: TimeSpan.FromSeconds(45));
        var login = AuthProblemMapper.Map(AuthFlow.Login, 429, retryAfter: TimeSpan.FromSeconds(45));

        google.Summary.ShouldBe("Too many attempts. Try again in 45 seconds.");
        google.Summary.ShouldBe(login.Summary);
        google.Kind.ShouldBe(AuthFailureKind.Throttled);
        google.RetryAfter.ShouldBe(TimeSpan.FromSeconds(45));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S10")]
    public void Map_Google429WithoutRetryAfter_AsksToWaitAMinute()
    {
        AuthProblemMapper.Map(AuthFlow.Google, 429).Summary.ShouldBe("Too many attempts. Please wait a minute and try again.");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(null)]
    public void Map_GoogleServerErrorOrNoAnswer_IsTheGenericUnavailableText(int? status)
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Google, status);

        failure.Kind.ShouldBe(AuthFailureKind.Unavailable);
        failure.Summary.ShouldBe("Sign-in is temporarily unavailable. Please try again in a moment.");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S2")]
    [InlineData(400, "We could not read your request. Please try again.")]
    [InlineData(413, "Something went wrong. Please reload the page and try again.")]
    [InlineData(415, "Something went wrong. Please reload the page and try again.")]
    public void Map_GoogleCommonRows_ApplyToGoogleToo(int status, string expected)
    {
        AuthProblemMapper.Map(AuthFlow.Google, status).Summary.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S2")]
    public void Map_NotVerifiedFlag_IsIgnoredOutsideTheGoogle401()
    {
        AuthProblemMapper.Map(AuthFlow.Login, 401, googleEmailNotVerified: true).Summary.ShouldBe("Invalid email or password.");
        AuthProblemMapper.Map(AuthFlow.Google, 409, googleEmailNotVerified: true).Summary.ShouldBe(UiText.GoogleConflict);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S2")]
    public void Map_Google_NeverShowsAuthWordingOrRegisterTexts()
    {
        foreach (var status in new int?[] { 400, 401, 404, 409, 413, 415, 429, 500, 503, null })
        {
            var summary = AuthProblemMapper.Map(AuthFlow.Google, status).Summary!;

            summary.ShouldNotContain("account with this email");
            summary.ShouldNotContain("Invalid email or password");
            summary.ShouldNotContain("sign-up");
        }
    }
}
