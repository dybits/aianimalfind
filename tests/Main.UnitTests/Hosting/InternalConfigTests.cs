using Main.Api.Hosting;
using Main.Infrastructure.Auth;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Hosting;

/// <summary>The two new non-secret keys of the internal route (FEAT-010): required, validated on start, and the failure names only the key.</summary>
public sealed class InternalConfigTests
{
    private static ServiceProvider Build(params (string Key, string? Value)[] overrides)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Mock.Of<Microsoft.Extensions.Hosting.IHostEnvironment>(e => e.EnvironmentName == "Development"));
        services.AddMainApi(TestConfiguration.Build(overrides), TestHostEnvironment.Development());
        return services.BuildServiceProvider();
    }

    [Theory]
    [Trait("AC", "FEAT-010/US-2/S8")]
    [InlineData("Jwt:InternalAudience")]
    [InlineData("Jwt:InternalCaller")]
    public void MissingKey_FailsStartNamingOnlyThatKey(string key)
    {
        using var provider = Build((key, null));

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        failure.Failures.ShouldBe([$"{key} is required."]);
        StartupFailureReporter.TryDescribe(failure, out var message).ShouldBeTrue();
        message!.ShouldContain(key);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void InternalAudienceEqualToTheUserAudience_FailsStart_WithoutPrintingTheValue()
    {
        using var provider = Build(("Jwt:InternalAudience", "aianimalfind-api"));

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        failure.Failures.ShouldBe(["Jwt:InternalAudience must differ from Jwt:Audience."]);
        failure.Failures.ShouldAllBe(text => !text.Contains("aianimalfind"));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void ValidConfiguration_Passes()
    {
        using var provider = Build();

        Should.NotThrow(provider.EnsureOptionsAreValid);
    }

    [Fact]
    public void Validator_ReportsEveryProblemAtOnce()
    {
        var result = new MainJwtOptionsValidator().Validate(null, new MainJwtOptions { Issuer = "https://localhost:7101", Audience = "a" });

        result.Failures.ShouldBe(["Jwt:InternalAudience is required.", "Jwt:InternalCaller is required."]);
    }
}
