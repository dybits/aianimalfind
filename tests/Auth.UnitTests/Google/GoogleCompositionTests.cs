using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Hosting;
using Auth.Infrastructure;
using Auth.Infrastructure.Accounts;
using Auth.Infrastructure.Google;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Google;

/// <summary>The real composition of the Auth services (never started, no connection opened) for the Google settings.</summary>
public sealed class GoogleCompositionTests
{
    private static ServiceProvider Build(Dictionary<string, string?>? overrides = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthApi(TestConfiguration.Build(overrides), TestHostEnvironment.Development());
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S3")]
    public void Startup_GoogleSettingsAbsent_ValidatesWithoutAnyGoogleValue()
    {
        using var provider = Build();

        Should.NotThrow(() => provider.GetRequiredService<IStartupValidator>().Validate());
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void Startup_GoogleEnabledWithoutAClientId_FailsNamingTheKeyAndNoValue()
    {
        using var provider = Build(new() { ["Authentication:Google:Enabled"] = "true" });

        var exception = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());

        exception.Message.ShouldContain("Authentication:Google:ClientId");
        exception.Message.ShouldNotContain("googleusercontent");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void Startup_GoogleEnabledWithAnInvalidClientId_FailsWithoutEchoingIt()
    {
        using var provider = Build(new() { ["Authentication:Google:Enabled"] = "true", ["Authentication:Google:ClientId"] = "JUNK-SENTINEL" });

        var exception = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());

        exception.Message.ShouldContain("Authentication:Google:ClientId");
        exception.Message.ShouldNotContain("SENTINEL");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S2")]
    public void Startup_GoogleEnabledWithAValidClientId_Validates()
    {
        using var provider = Build(new() { ["Authentication:Google:Enabled"] = "true", ["Authentication:Google:ClientId"] = TestGoogleTokens.ClientId });

        Should.NotThrow(() => provider.GetRequiredService<IStartupValidator>().Validate());
        provider.GetRequiredService<IOptions<GoogleOptions>>().Value.ClientId.ShouldBe(TestGoogleTokens.ClientId);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public void Composition_GoogleServices_ResolveInARequestScopeWithoutOpeningAnyConnection()
    {
        using var provider = Build(new() { ["Authentication:Google:Enabled"] = "true", ["Authentication:Google:ClientId"] = TestGoogleTokens.ClientId });
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<GoogleSignInHandler>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<IGoogleAccountService>().ShouldBeOfType<GoogleAccountService>();
        scope.ServiceProvider.GetRequiredService<IGoogleSignInRedemptionStore>().ShouldBeOfType<GoogleSignInRedemptionStore>();
        scope.ServiceProvider.GetRequiredService<IGoogleIdTokenValidator>().ShouldBeOfType<GoogleIdTokenValidator>();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-4/S3")]
    public void Composition_GoogleDisabled_StillResolvesEverythingBecauseNothingContactsGoogleUntilUsed()
    {
        using var provider = Build();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<GoogleSignInHandler>().ShouldNotBeNull();
    }
}
