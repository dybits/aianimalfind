using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.UnitTests.Configuration;

public sealed class AuthApiOptionsValidatorTests
{
    private readonly AuthApiOptionsValidator _validator = new();

    private static AuthApiOptions Valid() => new() { BaseUrl = "https://localhost:7101/" };

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void Validate_DefaultsWithBaseUrl_Succeeds()
    {
        _validator.Validate(null, Valid()).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S8")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_BaseUrlMissing_FailsNamingTheKey(string? value)
    {
        var options = Valid();
        options.BaseUrl = value;

        var result = _validator.Validate(null, options);

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldHaveSingleItem().ShouldBe("AuthApi:BaseUrl is required.");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S8")]
    [InlineData("http://localhost:7101/")]
    [InlineData("localhost:7101")]
    [InlineData("/relative")]
    [InlineData("https://user:secret-pass@auth.example/")]
    [InlineData("https://auth.example/?x=1")]
    [InlineData("https://auth.example/#frag")]
    [InlineData("https://auth.example/api")]
    public void Validate_BaseUrlInvalid_FailsWithoutEchoingTheValue(string value)
    {
        var options = Valid();
        options.BaseUrl = value;

        var result = _validator.Validate(null, options);

        result.Failed.ShouldBeTrue();
        var message = result.Failures.ShouldHaveSingleItem();
        message.ShouldStartWith("AuthApi:BaseUrl must be");
        message.ShouldNotContain("secret-pass");
        message.ShouldNotContain("auth.example");
        message.ShouldNotContain(value);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S8")]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(65, true)]
    [InlineData(120, true)]
    [InlineData(121, false)]
    public void Validate_Timeout_IsBoundedFiveSecondsToTwoMinutes(int seconds, bool valid)
    {
        var options = Valid();
        options.Timeout = TimeSpan.FromSeconds(seconds);

        var result = _validator.Validate(null, options);

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.Failures.ShouldHaveSingleItem().ShouldContain("AuthApi:Timeout");
        }
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S8")]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    public void Validate_LogoutTimeout_IsBoundedOneToThirtySeconds(int seconds, bool valid)
    {
        var options = Valid();
        options.LogoutTimeout = TimeSpan.FromSeconds(seconds);

        var result = _validator.Validate(null, options);

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.Failures.ShouldHaveSingleItem().ShouldContain("AuthApi:LogoutTimeout");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void Validate_SeveralProblems_ReportsAllOfThem()
    {
        var options = new AuthApiOptions { BaseUrl = null, Timeout = TimeSpan.Zero, LogoutTimeout = TimeSpan.Zero };

        _validator.Validate(null, options).Failures!.Count().ShouldBe(3);
    }
}

public sealed class SessionOptionsValidatorTests
{
    private readonly SessionOptionsValidator _validator = new();

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S1")]
    public void Validate_Defaults_Succeed()
    {
        _validator.Validate(null, new SessionOptions()).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S1")]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public void Validate_RefreshBeforeExpiry_IsBoundedZeroToFiveMinutes(int seconds, bool valid)
    {
        var options = new SessionOptions { RefreshBeforeExpiry = TimeSpan.FromSeconds(seconds) };

        var result = _validator.Validate(null, options);

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.Failures.ShouldHaveSingleItem().ShouldContain("Session:RefreshBeforeExpiry");
        }
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S4")]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public void Validate_RefreshResultCacheDuration_IsBoundedFiveToSixtySeconds(int seconds, bool valid)
    {
        var options = new SessionOptions { RefreshResultCacheDuration = TimeSpan.FromSeconds(seconds) };

        var result = _validator.Validate(null, options);

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.Failures.ShouldHaveSingleItem().ShouldContain("Session:RefreshResultCacheDuration");
        }
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S5")]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public void Validate_RefreshFailureBackoff_IsBoundedFiveToThreeHundredSeconds(int seconds, bool valid)
    {
        var options = new SessionOptions { RefreshFailureBackoff = TimeSpan.FromSeconds(seconds) };

        var result = _validator.Validate(null, options);

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.Failures.ShouldHaveSingleItem().ShouldContain("Session:RefreshFailureBackoff");
        }
    }
}
