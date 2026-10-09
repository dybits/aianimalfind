using Auth.Infrastructure.Google;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.UnitTests.Google;

/// <summary>The composition of the Google services: everything resolves, and nothing contacts Google by being created.</summary>
public sealed class GoogleServiceRegistrationTests
{
    private static ServiceProvider Build(Dictionary<string, string?> values)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddAuthGoogle(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
        return services.BuildServiceProvider(validateScopes: true);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void Services_Resolve_WithoutAnyNetworkAccess()
    {
        using var provider = Build(new() { ["Authentication:Google:Enabled"] = "true", ["Authentication:Google:ClientId"] = GoogleOptionsValidatorTests.FakeClientId });

        provider.GetRequiredService<IGoogleSigningKeySource>().ShouldBeOfType<GoogleSigningKeySource>();
        provider.GetRequiredService<IGoogleIdTokenValidator>().ShouldBeOfType<GoogleIdTokenValidator>();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void KeySourceAndValidator_AreSingletons()
    {
        using var provider = Build([]);

        provider.GetRequiredService<IGoogleSigningKeySource>().ShouldBeSameAs(provider.GetRequiredService<IGoogleSigningKeySource>());
        provider.GetRequiredService<IGoogleIdTokenValidator>().ShouldBeSameAs(provider.GetRequiredService<IGoogleIdTokenValidator>());
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void NamedGoogleHttpClient_HasAFiveSecondTimeout()
    {
        using var provider = Build([]);

        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(GoogleSigningKeySource.HttpClientName);

        client.Timeout.ShouldBe(TimeSpan.FromSeconds(5));
    }
}
