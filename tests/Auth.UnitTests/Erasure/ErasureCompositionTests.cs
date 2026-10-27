using Auth.Infrastructure;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace Auth.UnitTests.Erasure;

/// <summary>The erasure services resolve from the real composition without opening a connection or calling Main (FEAT-010).</summary>
public sealed class ErasureCompositionTests
{
    private static ServiceProvider Build(IDictionary<string, string?>? overrides = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Mock.Of<IClientIpAccessor>());
        services.AddAuthInfrastructure(TestConfiguration.Build(overrides));
        return services.BuildServiceProvider();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public void Composition_ResolvesTheDeletionServiceTheDeliveryAndTheTokenIssuer()
    {
        using var provider = Build();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IAccountDeletionService>().ShouldBeOfType<AccountDeletionService>();
        scope.ServiceProvider.GetRequiredService<IMainErasureDelivery>().ShouldBeOfType<MainErasureDelivery>();
        scope.ServiceProvider.GetRequiredService<IMainErasureClient>().ShouldBeOfType<MainErasureClient>();
        scope.ServiceProvider.GetRequiredService<IPendingErasureStore>().ShouldNotBeNull();
        provider.GetRequiredService<IServiceTokenIssuer>().ShouldBeOfType<ServiceTokenIssuer>();
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void Composition_TheSignalIsOneSharedInstance_ForTheServiceAndTheRetrier()
    {
        using var provider = Build();

        provider.GetRequiredService<IErasureDeliverySignal>().ShouldBeSameAs(provider.GetRequiredService<ErasureDeliverySignal>());
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void Composition_TheRetrierCanBeConstructed()
    {
        using var provider = Build();

        ActivatorUtilities.CreateInstance<ErasureDeliveryRetrier>(provider).ShouldBeAssignableTo<IHostedService>();
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Startup_MissingMainBaseUrl_FailsNamingOnlyTheKey()
    {
        using var provider = Build(new Dictionary<string, string?> { ["Erasure:MainBaseUrl"] = null });

        var exception = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());

        exception.Message.ShouldContain("Erasure:MainBaseUrl");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Startup_ServiceTokenAudienceEqualToTheUserAudience_Fails()
    {
        using var provider = Build(new Dictionary<string, string?> { ["Erasure:ServiceTokenAudience"] = "aianimalfind-api" });

        var exception = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());

        exception.Message.ShouldContain("Erasure:ServiceTokenAudience");
        exception.Message.ShouldContain("Jwt:Audience");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Startup_AudienceComparisonFollowsAConfiguredUserAudience()
    {
        using var provider = Build(new Dictionary<string, string?> { ["Jwt:Audience"] = "custom-user-audience", ["Erasure:ServiceTokenAudience"] = "custom-user-audience" });

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate())
            .Message.ShouldContain("Erasure:ServiceTokenAudience");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Startup_TheShippedAppsettings_AreValidTogetherWithTheDevelopmentFile()
    {
        var root = FindRepositoryRoot();
        var apiDirectory = Path.Combine(root, "src", "Services", "Auth", "Auth.Api");
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(apiDirectory, "appsettings.json"), optional: false)
            .AddJsonFile(Path.Combine(apiDirectory, "appsettings.Development.json"), optional: false)
            .Build();

        var options = new ErasureOptions();
        configuration.GetSection("Erasure").Bind(options);

        var jwtAudience = configuration["Jwt:Audience"];
        new ErasureOptionsValidator(jwtAudience, Mock.Of<IHostEnvironment>(e => e.EnvironmentName == "Development"))
            .Validate(null, options).Succeeded.ShouldBeTrue();
        options.ServiceTokenLifetime.ShouldBe(TimeSpan.FromSeconds(60));
        options.MainBaseUrl.ShouldBe("https://localhost:7301");
        options.ServiceTokenAudience.ShouldBe("aianimalfind-main-internal");
        options.ServiceTokenSubject.ShouldBe("service:auth");
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
