using Main.Api.Hosting;
using Main.Infrastructure.Auth;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;
using Moq;

namespace Main.UnitTests.Hosting;

/// <summary>
/// The token rules of ADR-0012 section 1, exercised with tokens signed by an in-memory RSA key: what is accepted and which forged or
/// stale tokens are refused. (The JwtBearer handler itself applies these parameters; the live key retrieval is a manual check.)
/// </summary>
public sealed class AuthenticationSetupTests : IDisposable
{
    private readonly TestTokens _tokens = new();

    public void Dispose() => _tokens.Dispose();

    private TokenValidationParameters Parameters(Action<MainJwtOptions>? configure = null)
    {
        var options = new MainJwtOptions { Issuer = TestTokens.Issuer, Audience = TestTokens.Audience };
        configure?.Invoke(options);
        var parameters = AuthenticationSetup.CreateValidationParameters(options);
        parameters.IssuerSigningKeys = [_tokens.PublicKey];
        return parameters;
    }

    private Task<TokenValidationResult> ValidateAsync(string token, TokenValidationParameters? parameters = null) =>
        new JsonWebTokenHandler().ValidateTokenAsync(token, parameters ?? Parameters());

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task Validate_AValidAccessToken_YieldsThePrincipalWithSubjectEmailAndRoles()
    {
        var subject = Guid.Parse("11111111-2222-3333-4444-555555555555");

        var result = await ValidateAsync(_tokens.Create(subject, "anna@example.com", ["User", "Moderator"]));

        result.IsValid.ShouldBeTrue();
        result.ClaimsIdentity.FindFirst("sub")!.Value.ShouldBe(subject.ToString("D"));
        result.ClaimsIdentity.FindFirst("email")!.Value.ShouldBe("anna@example.com");
        result.ClaimsIdentity.FindAll("role").Select(claim => claim.Value).ShouldBe(["User", "Moderator"]);
        result.ClaimsIdentity.NameClaimType.ShouldBe("sub");
        result.ClaimsIdentity.RoleClaimType.ShouldBe("role");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task Validate_WrongTokenType_IsRefused()
    {
        (await ValidateAsync(_tokens.Create(tokenType: "JWT"))).IsValid.ShouldBeFalse();
        (await ValidateAsync(_tokens.Create(tokenType: "id_token"))).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task Validate_WrongIssuerOrAudience_IsRefused()
    {
        (await ValidateAsync(_tokens.Create(issuer: "https://evil.example"))).IsValid.ShouldBeFalse();
        (await ValidateAsync(_tokens.Create(audience: "another-api"))).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task Validate_ExpiredBeyondTheSkewOrNotYetValid_IsRefused()
    {
        var expired = _tokens.Create(notBefore: DateTime.UtcNow.AddMinutes(-30), expires: DateTime.UtcNow.AddMinutes(-5));
        var future = _tokens.Create(notBefore: DateTime.UtcNow.AddMinutes(10), expires: DateTime.UtcNow.AddMinutes(25));

        (await ValidateAsync(expired)).IsValid.ShouldBeFalse();
        (await ValidateAsync(future)).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task Validate_ExpiredWithinTheClockSkew_IsStillAccepted()
    {
        var token = _tokens.Create(notBefore: DateTime.UtcNow.AddMinutes(-16), expires: DateTime.UtcNow.AddSeconds(-30));

        (await ValidateAsync(token)).IsValid.ShouldBeTrue();
        (await ValidateAsync(token, Parameters(options => options.ClockSkew = TimeSpan.Zero))).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task Validate_Hs256TokenSignedWithASymmetricKey_IsRefused()
    {
        var token = _tokens.Create(signingKey: TestTokens.SymmetricKey(), algorithm: SecurityAlgorithms.HmacSha256);

        (await ValidateAsync(token)).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task Validate_UnsignedToken_IsRefused()
    {
        (await ValidateAsync(_tokens.Create(signed: false))).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task Validate_TokenWithoutAKeyId_IsRefusedBecauseKeysAreMatchedByKid()
    {
        (await ValidateAsync(_tokens.Create(keyId: null))).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task Validate_UnknownKeyId_IsRefused()
    {
        (await ValidateAsync(_tokens.Create(keyId: "another-key"))).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task Validate_TokenSignedWithAnotherRsaKey_IsRefused()
    {
        using var other = new TestTokens();

        (await ValidateAsync(other.Create())).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task Validate_TamperedPayload_IsRefused()
    {
        var parts = _tokens.Create(email: "anna@example.com").Split('.');
        var forged = Base64UrlEncoder.Encode(System.Text.Encoding.UTF8.GetBytes(
            System.Text.Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(parts[1])).Replace("anna@example.com", "boss@example.com", StringComparison.Ordinal)));

        (await ValidateAsync($"{parts[0]}.{forged}.{parts[2]}")).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public void Parameters_AreExactlyTheRulesOfTheDesign()
    {
        var parameters = Parameters();

        parameters.ValidateIssuer.ShouldBeTrue();
        parameters.ValidateAudience.ShouldBeTrue();
        parameters.ValidateLifetime.ShouldBeTrue();
        parameters.ValidateIssuerSigningKey.ShouldBeTrue();
        parameters.RequireSignedTokens.ShouldBeTrue();
        parameters.RequireExpirationTime.ShouldBeTrue();
        parameters.TryAllIssuerSigningKeys.ShouldBeFalse();
        parameters.ValidAlgorithms.ShouldBe([SecurityAlgorithms.RsaSha256]);
        parameters.ValidTypes.ShouldBe(["at+jwt"]);
        parameters.ValidIssuer.ShouldBe(TestTokens.Issuer);
        parameters.ValidAudience.ShouldBe(TestTokens.Audience);
        parameters.ClockSkew.ShouldBe(TimeSpan.FromMinutes(1));
        parameters.NameClaimType.ShouldBe("sub");
        parameters.RoleClaimType.ShouldBe("role");
    }

    [Fact]
    public void Parameters_NullOptions_Throw()
    {
        Should.Throw<ArgumentNullException>(() => AuthenticationSetup.CreateValidationParameters(null!));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public void JwtBearerOptions_AreConfiguredWithoutMappingKeepingNothingAndWithALazyKeyManager()
    {
        var configurer = new ConfigureJwtBearerOptions(
            Options.Create(new MainJwtOptions { Issuer = TestTokens.Issuer, Audience = TestTokens.Audience }),
            Options.Create(new AuthApiOptions { BaseUrl = "https://localhost:7101/" }),
            new AuthJwksRetriever(),
            Mock.Of<IDocumentRetriever>(MockBehavior.Strict));
        var options = new JwtBearerOptions();

        configurer.Configure(JwtBearerDefaults.AuthenticationScheme, options);

        options.MapInboundClaims.ShouldBeFalse();
        options.SaveToken.ShouldBeFalse();
        options.IncludeErrorDetails.ShouldBeFalse();
        options.RefreshOnIssuerKeyNotFound.ShouldBeTrue();
        options.TokenValidationParameters.ValidTypes.ShouldBe(["at+jwt"]);
        var manager = options.ConfigurationManager.ShouldBeOfType<ConfigurationManager<Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfiguration>>();
        manager.MetadataAddress.ShouldBe("https://localhost:7101/.well-known/jwks.json");
        manager.AutomaticRefreshInterval.ShouldBe(TimeSpan.FromHours(6));
        manager.RefreshInterval.ShouldBe(TimeSpan.FromMinutes(5));
        options.Events.OnAuthenticationFailed.ShouldNotBeNull();
        options.Events.OnChallenge.ShouldNotBeNull();
        options.Events.OnForbidden.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public async Task JwtBearerEvents_ChallengeAndForbid_AreNoStore()
    {
        var configurer = new ConfigureJwtBearerOptions(
            Options.Create(new MainJwtOptions { Issuer = TestTokens.Issuer, Audience = TestTokens.Audience }),
            Options.Create(new AuthApiOptions { BaseUrl = "https://localhost:7101/" }),
            new AuthJwksRetriever(),
            Mock.Of<IDocumentRetriever>(MockBehavior.Strict));
        var options = new JwtBearerOptions();
        configurer.Configure(JwtBearerDefaults.AuthenticationScheme, options);
        var scheme = new Microsoft.AspNetCore.Authentication.AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler));
        var challenged = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        var forbidden = new Microsoft.AspNetCore.Http.DefaultHttpContext();

        await options.Events.OnChallenge(new JwtBearerChallengeContext(challenged, scheme, options, new Microsoft.AspNetCore.Authentication.AuthenticationProperties()));
        await options.Events.OnForbidden(new ForbiddenContext(forbidden, scheme, options));

        challenged.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        forbidden.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
    }

    [Fact]
    public void JwtBearerOptions_OtherSchemes_AreLeftAlone()
    {
        var configurer = new ConfigureJwtBearerOptions(
            Options.Create(new MainJwtOptions { Issuer = TestTokens.Issuer, Audience = TestTokens.Audience }),
            Options.Create(new AuthApiOptions { BaseUrl = "https://localhost:7101/" }),
            new AuthJwksRetriever(),
            Mock.Of<IDocumentRetriever>(MockBehavior.Strict));
        var options = new JwtBearerOptions();

        configurer.Configure("Other", options);

        options.ConfigurationManager.ShouldBeNull();
        Should.Throw<ArgumentNullException>(() => configurer.Configure("x", null!));
    }

    [Fact]
    public void ConfigurationManager_RefreshIntervalsAreTheDocumentedOnes()
    {
        AuthenticationSetup.AutomaticRefreshInterval.ShouldBe(TimeSpan.FromHours(6));
        AuthenticationSetup.RefreshInterval.ShouldBe(TimeSpan.FromMinutes(5));
        AuthenticationSetup.AccessTokenType.ShouldBe("at+jwt");
    }
}
