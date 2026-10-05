using Auth.Api.Hosting;
using Auth.Infrastructure;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.Tokens;

public sealed class ConfigureJwtBearerOptionsTests
{
    [Fact]
    [Trait("AC", "US-5/S5")]
    public void Configure_BearerScheme_KeepsClaimsUnmappedAndAppliesTheValidationRules()
    {
        using var keys = TestSigningKeys.Provider();
        var configure = new ConfigureJwtBearerOptions(Options.Create(TestSigningKeys.Options()), keys);
        var options = new JwtBearerOptions();

        configure.Configure(JwtBearerDefaults.AuthenticationScheme, options);

        options.MapInboundClaims.ShouldBeFalse();
        options.SaveToken.ShouldBeFalse();
        options.IncludeErrorDetails.ShouldBeFalse();
        options.TokenValidationParameters.ValidAlgorithms.ShouldBe([SecurityAlgorithms.RsaSha256]);
        options.TokenValidationParameters.ValidTypes.ShouldBe(["at+jwt"]);
        options.TokenValidationParameters.ValidIssuer.ShouldBe(TestSigningKeys.Issuer);
        options.TokenValidationParameters.ValidAudience.ShouldBe("aianimalfind-api");
        options.TokenValidationParameters.IssuerSigningKeys.ShouldBe(keys.ValidationKeys);
        options.TokenValidationParameters.NameClaimType.ShouldBe("sub");
        options.TokenValidationParameters.RoleClaimType.ShouldBe("role");
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public void Configure_OtherScheme_LeavesTheOptionsUntouched()
    {
        using var keys = TestSigningKeys.Provider();
        var configure = new ConfigureJwtBearerOptions(Options.Create(TestSigningKeys.Options()), keys);
        var options = new JwtBearerOptions();

        configure.Configure("Other", options);

        options.MapInboundClaims.ShouldBeTrue();
        options.TokenValidationParameters.ValidTypes.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "US-5/S5")]
    public void AddAuthJwtAuthentication_Registered_ConfiguresTheBearerSchemeFromTheJwtSettings()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthInfrastructure(TestConfiguration.Build());
        services.AddAuthJwtAuthentication();
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);

        options.MapInboundClaims.ShouldBeFalse();
        options.TokenValidationParameters.ValidTypes.ShouldBe(["at+jwt"]);
        options.TokenValidationParameters.ValidIssuer.ShouldBe(TestSigningKeys.Issuer);
    }
}
