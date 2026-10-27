using Main.Infrastructure.Auth;

namespace Main.UnitTests.Hosting;

public sealed class AuthOptionsValidatorTests
{
    private static readonly AuthApiOptionsValidator _authApi = new();
    private static readonly MainJwtOptionsValidator _jwt = new();

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S8")]
    [InlineData("https://localhost:7101/", true)]
    [InlineData("https://auth.example.com/", true)]
    [InlineData("https://auth.example.com", true)]
    [InlineData("http://localhost:5101/", false)]
    [InlineData("https://auth.example.com/api", false)]
    [InlineData("https://user:pass@auth.example.com/", false)]
    [InlineData("https://auth.example.com/?x=1", false)]
    [InlineData("https://auth.example.com/#x", false)]
    [InlineData("auth.example.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void AuthApiBaseUrl_MustBeAnHttpsRootWithoutCredentialsQueryOrFragment(string? baseUrl, bool valid)
    {
        var result = _authApi.Validate(null, new AuthApiOptions { BaseUrl = baseUrl });

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.FailureMessage!.ShouldContain("AuthApi:BaseUrl");
            result.FailureMessage!.ShouldNotContain("pass");
        }
    }

    [Fact]
    public void Jwt_ValidSettingsPass()
    {
        _jwt.Validate(null, new MainJwtOptions { Issuer = "https://localhost:7101", Audience = "aianimalfind-api", InternalAudience = "aianimalfind-main-internal", InternalCaller = "service:auth" }).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S8")]
    [InlineData(null, "aianimalfind-api", "Jwt:Issuer")]
    [InlineData("", "aianimalfind-api", "Jwt:Issuer")]
    [InlineData("http://localhost:5101", "aianimalfind-api", "Jwt:Issuer")]
    [InlineData("not a url", "aianimalfind-api", "Jwt:Issuer")]
    [InlineData("https://localhost:7101", null, "Jwt:Audience")]
    [InlineData("https://localhost:7101", " ", "Jwt:Audience")]
    public void Jwt_MissingOrWeakIssuerOrAudience_NamesTheKey(string? issuer, string? audience, string key)
    {
        var result = _jwt.Validate(null, new MainJwtOptions { Issuer = issuer, Audience = audience });

        result.Failed.ShouldBeTrue();
        result.FailureMessage!.ShouldContain(key);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S8")]
    [InlineData(-1)]
    [InlineData(301)]
    public void Jwt_ClockSkewOutsideZeroToFiveMinutes_IsRejected(int seconds)
    {
        var result = _jwt.Validate(null, new MainJwtOptions { Issuer = "https://localhost:7101", Audience = "a", ClockSkew = TimeSpan.FromSeconds(seconds) });

        result.FailureMessage!.ShouldContain("Jwt:ClockSkew");
    }

    [Fact]
    public void Validators_NullOptions_Throw()
    {
        Should.Throw<ArgumentNullException>(() => _authApi.Validate(null, null!));
        Should.Throw<ArgumentNullException>(() => _jwt.Validate(null, null!));
    }
}
