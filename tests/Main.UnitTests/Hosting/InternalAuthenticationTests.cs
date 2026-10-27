using System.Security.Claims;
using Main.Api.Hosting;
using Main.Infrastructure.Auth;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Moq;

namespace Main.UnitTests.Hosting;

/// <summary>
/// The <c>Internal</c> scheme and the <c>InternalErasure</c> policy (FEAT-010, ADR-0021): a separate audience, so a user token never
/// passes on the internal route and a service token never passes as a user; only the configured caller with the right scope is
/// authorised. The live JWKS fetch is a manual check.
/// </summary>
public sealed class InternalAuthenticationTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly TestTokens _tokens = new();

    public void Dispose() => _tokens.Dispose();

    private static MainJwtOptions Options() => new()
    {
        Issuer = TestTokens.Issuer,
        Audience = TestTokens.Audience,
        InternalAudience = TestTokens.InternalAudience,
        InternalCaller = "service:auth",
    };

    private TokenValidationParameters Internal()
    {
        var parameters = InternalAuthentication.CreateValidationParameters(Options());
        parameters.IssuerSigningKeys = [_tokens.PublicKey];
        return parameters;
    }

    private TokenValidationParameters UserScheme()
    {
        var parameters = AuthenticationSetup.CreateValidationParameters(Options());
        parameters.IssuerSigningKeys = [_tokens.PublicKey];
        return parameters;
    }

    private static Task<TokenValidationResult> ValidateAsync(string token, TokenValidationParameters parameters) =>
        new JsonWebTokenHandler().ValidateTokenAsync(token, parameters);

    // --- token validation -----------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task InternalScheme_AcceptsAServiceTokenWithTheInternalAudience()
    {
        var result = await ValidateAsync(_tokens.CreateServiceToken(), Internal());

        result.IsValid.ShouldBeTrue();
        result.ClaimsIdentity.FindFirst("sub")!.Value.ShouldBe("service:auth");
        result.ClaimsIdentity.FindFirst("scope")!.Value.ShouldBe("users.erase");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task InternalScheme_RejectsAUserAccessToken()
    {
        (await ValidateAsync(_tokens.Create(_user, "anna@example.com", ["Admin"]), Internal())).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task UserScheme_RejectsAServiceToken()
    {
        (await ValidateAsync(_tokens.CreateServiceToken(), UserScheme())).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task UserScheme_StillAcceptsUserTokens_AndTheAudiencesAreDifferent()
    {
        (await ValidateAsync(_tokens.Create(_user), UserScheme())).IsValid.ShouldBeTrue();
        UserScheme().ValidAudience.ShouldBe("aianimalfind-api");
        Internal().ValidAudience.ShouldBe("aianimalfind-main-internal");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task InternalScheme_RejectsWrongTypeIssuerAndExpiredTokens()
    {
        (await ValidateAsync(_tokens.CreateServiceToken(tokenType: "JWT"), Internal())).IsValid.ShouldBeFalse();
        (await ValidateAsync(_tokens.CreateServiceToken(issuer: "https://evil.example"), Internal())).IsValid.ShouldBeFalse();
        (await ValidateAsync(_tokens.CreateServiceToken(expires: DateTime.UtcNow.AddMinutes(-10)), Internal())).IsValid.ShouldBeFalse();
        (await ValidateAsync(_tokens.CreateServiceToken(audience: "aianimalfind-api"), Internal())).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task InternalScheme_RejectsATokenSignedWithAnotherKeyOrWithoutAKeyId()
    {
        using var other = new TestTokens();

        (await ValidateAsync(other.CreateServiceToken(), Internal())).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public void InternalScheme_HasTheSameRulesAsTheUserSchemeExceptTheAudience()
    {
        var parameters = Internal();

        parameters.ValidateIssuer.ShouldBeTrue();
        parameters.ValidateAudience.ShouldBeTrue();
        parameters.ValidateLifetime.ShouldBeTrue();
        parameters.RequireSignedTokens.ShouldBeTrue();
        parameters.TryAllIssuerSigningKeys.ShouldBeFalse();
        parameters.ValidAlgorithms.ShouldBe([SecurityAlgorithms.RsaSha256]);
        parameters.ValidTypes.ShouldBe(["at+jwt"]);
        parameters.ValidIssuer.ShouldBe(TestTokens.Issuer);
        parameters.NameClaimType.ShouldBe("sub");
    }

    // --- scheme configuration -----------------------------------------------------------------------------------------------

    private static ConfigureJwtBearerOptions Configurer() => new(
        Microsoft.Extensions.Options.Options.Create(Options()),
        Microsoft.Extensions.Options.Options.Create(new AuthApiOptions { BaseUrl = "https://localhost:7101/" }),
        new AuthJwksRetriever(),
        Mock.Of<IDocumentRetriever>(MockBehavior.Strict));

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public void ConfigureJwtBearerOptions_ConfiguresBothSchemes_WithOneSharedKeyManager()
    {
        var configurer = Configurer();
        var user = new JwtBearerOptions();
        var service = new JwtBearerOptions();

        configurer.Configure(JwtBearerDefaults.AuthenticationScheme, user);
        configurer.Configure(InternalAuthentication.Scheme, service);

        user.TokenValidationParameters.ValidAudience.ShouldBe("aianimalfind-api");
        service.TokenValidationParameters.ValidAudience.ShouldBe("aianimalfind-main-internal");
        service.ConfigurationManager.ShouldBeSameAs(user.ConfigurationManager);
        service.ConfigurationManager.ShouldBeOfType<ConfigurationManager<OpenIdConnectConfiguration>>();
        service.MapInboundClaims.ShouldBeFalse();
        service.SaveToken.ShouldBeFalse();
        service.IncludeErrorDetails.ShouldBeFalse();
        service.RefreshOnIssuerKeyNotFound.ShouldBeTrue();
        service.TokenValidationParameters.TryAllIssuerSigningKeys.ShouldBeFalse();
        service.Events.OnChallenge.ShouldNotBeNull();
    }

    [Fact]
    public void ConfigureJwtBearerOptions_LeavesOtherSchemesAlone()
    {
        var other = new JwtBearerOptions();

        Configurer().Configure("Other", other);

        other.ConfigurationManager.ShouldBeNull();
        other.TokenValidationParameters.ValidAudience.ShouldBeNull();
    }

    [Fact]
    public async Task AddMainJwtAuthentication_RegistersTheTwoSchemes()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMainJwtAuthentication();
        using var provider = services.BuildServiceProvider();

        var schemes = provider.GetRequiredService<Microsoft.AspNetCore.Authentication.IAuthenticationSchemeProvider>();

        (await schemes.GetSchemeAsync("Bearer")).ShouldNotBeNull();
        (await schemes.GetSchemeAsync("Internal")).ShouldNotBeNull();
        (await schemes.GetDefaultAuthenticateSchemeAsync())!.Name.ShouldBe("Bearer");
    }

    // --- the policy: authorization matrix -------------------------------------------------------------------------------------

    private static readonly Guid _routeUser = Guid.Parse("22222222-3333-4444-5555-666666666666");

    /// <summary>A principal bound to the route user (<c>erase_user</c>) with a <c>jti</c>, plus the given claims.</summary>
    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims) =>
        Raw([.. claims, ("erase_user", _routeUser.ToString("D")), ("jti", "token-1")]);

    /// <summary>A principal with exactly the given claims.</summary>
    private static ClaimsPrincipal Raw(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(claim => new Claim(claim.Type, claim.Value)), "Internal", "sub", "role"));

    private static DefaultHttpContext Route(string? userId)
    {
        var context = new DefaultHttpContext();
        if (userId is not null)
        {
            context.Request.RouteValues["userId"] = userId;
        }

        return context;
    }

    private static async Task<bool> AuthorizeAsync(ClaimsPrincipal principal, string? caller = "service:auth", string? routeUser = "22222222-3333-4444-5555-666666666666")
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(MainPolicies.Configure);
        services.AddSingleton<IAuthorizationHandler, InternalCallerHandler>();
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new MainJwtOptions { InternalCaller = caller }));
        services.AddScoped<IAuthorizationHandler>(_ => Mock.Of<IAuthorizationHandler>());
        await using var provider = services.BuildServiceProvider();

        var result = await provider.GetRequiredService<IAuthorizationService>().AuthorizeAsync(principal, Route(routeUser), MainPolicies.InternalErasure);
        return result.Succeeded;
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task Policy_TheServiceTokenWithTheScope_IsAuthorised()
    {
        (await AuthorizeAsync(Principal(("sub", "service:auth"), ("scope", "users.erase")))).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task Policy_ASpaceSeparatedScopeList_IsAuthorisedWhenItNamesTheScope()
    {
        (await AuthorizeAsync(Principal(("sub", "service:auth"), ("scope", "users.read users.erase")))).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task Policy_ATokenBoundToUserA_OnUserBsRoute_IsRefused()
    {
        var userB = Guid.Parse("99999999-3333-4444-5555-666666666666").ToString("D");

        (await AuthorizeAsync(Principal(("sub", "service:auth"), ("scope", "users.erase")), routeUser: userB)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task Policy_MissingEraseUserClaim_IsRefused()
    {
        (await AuthorizeAsync(Raw(("sub", "service:auth"), ("scope", "users.erase"), ("jti", "token-1")))).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task Policy_MissingOrBlankJti_IsRefused()
    {
        var bound = ("erase_user", _routeUser.ToString("D"));

        (await AuthorizeAsync(Raw(("sub", "service:auth"), ("scope", "users.erase"), bound))).ShouldBeFalse();
        (await AuthorizeAsync(Raw(("sub", "service:auth"), ("scope", "users.erase"), bound, ("jti", " ")))).ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-010/US-2/S5")]
    [InlineData("not-a-guid")]
    [InlineData("")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Policy_AnUnparsableOrEmptyEraseUser_IsRefused(string value)
    {
        (await AuthorizeAsync(Raw(("sub", "service:auth"), ("scope", "users.erase"), ("jti", "t"), ("erase_user", value)))).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task Policy_TwoEraseUserClaims_AreRefused()
    {
        (await AuthorizeAsync(Raw(
            ("sub", "service:auth"), ("scope", "users.erase"), ("jti", "t"),
            ("erase_user", _routeUser.ToString("D")), ("erase_user", Guid.NewGuid().ToString("D"))))).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task Policy_ComparesTheRouteUserAfterParsing_SoCaseAndFormatDoNotMatter()
    {
        var principal = Raw(("sub", "service:auth"), ("scope", "users.erase"), ("jti", "t"), ("erase_user", _routeUser.ToString("D").ToUpperInvariant()));

        (await AuthorizeAsync(principal, routeUser: _routeUser.ToString("N"))).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task Policy_WithoutAnHttpContextOrRouteUser_IsRefused()
    {
        (await AuthorizeAsync(Principal(("sub", "service:auth"), ("scope", "users.erase")), routeUser: null)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public void InternalScheme_ClockSkew_IsThirtySeconds_EvenWhenTheUserSchemeAllowsMore()
    {
        var options = Options();
        options.ClockSkew = TimeSpan.FromMinutes(5);

        InternalAuthentication.CreateValidationParameters(options).ClockSkew.ShouldBe(TimeSpan.FromSeconds(30));
        AuthenticationSetup.CreateValidationParameters(options).ClockSkew.ShouldBe(TimeSpan.FromMinutes(5));

        options.ClockSkew = TimeSpan.FromSeconds(10);
        InternalAuthentication.CreateValidationParameters(options).ClockSkew.ShouldBe(TimeSpan.FromSeconds(10));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task Policy_Anonymous_IsRefused()
    {
        (await AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity()))).ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-010/US-2/S5")]
    [InlineData("User")]
    [InlineData("Moderator")]
    [InlineData("Admin")]
    public async Task Policy_AUserTokenOfAnyRole_IsRefused(string role)
    {
        (await AuthorizeAsync(Principal(("sub", _user.ToString("D")), ("email", "anna@example.com"), ("role", role)))).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task Policy_AnotherSubjectEvenWithTheScope_IsRefused()
    {
        (await AuthorizeAsync(Principal(("sub", "service:other"), ("scope", "users.erase")))).ShouldBeFalse();
        (await AuthorizeAsync(Principal(("sub", _user.ToString("D")), ("scope", "users.erase")))).ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-010/US-2/S5")]
    [InlineData("users.read")]
    [InlineData("users.erase.all")]
    [InlineData("USERS.ERASE")]
    [InlineData("")]
    public async Task Policy_TheCallerWithAWrongOrMissingScope_IsRefused(string scope)
    {
        (await AuthorizeAsync(Principal(("sub", "service:auth"), ("scope", scope)))).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task Policy_NoScopeClaim_IsRefused()
    {
        (await AuthorizeAsync(Principal(("sub", "service:auth")))).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task Policy_TwoSubjects_AreRefused()
    {
        (await AuthorizeAsync(Principal(("sub", "service:auth"), ("sub", _user.ToString("D")), ("scope", "users.erase")))).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public async Task Policy_WithoutAConfiguredCaller_RefusesEveryone()
    {
        (await AuthorizeAsync(Principal(("sub", string.Empty), ("scope", "users.erase")), caller: null)).ShouldBeFalse();
        (await AuthorizeAsync(Principal(("scope", "users.erase")), caller: null)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S5")]
    public void Policy_IsBoundToTheInternalSchemeOnly()
    {
        var options = new AuthorizationOptions();
        MainPolicies.Configure(options);

        var policy = options.GetPolicy(MainPolicies.InternalErasure)!;

        policy.AuthenticationSchemes.ShouldBe(["Internal"]);
        policy.Requirements.OfType<InternalCallerRequirement>().Single().Scope.ShouldBe("users.erase");
        options.GetPolicy(MainPolicies.Authenticated)!.AuthenticationSchemes.ShouldBe(["Bearer"]);
        options.GetPolicy(MainPolicies.Moderator)!.AuthenticationSchemes.ShouldBe(["Bearer"]);
    }
}
