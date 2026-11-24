using AIAnimalFind.Web.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>Start-up guards of a hosted run (FEAT-018, ADR-0028): in-memory configuration, no host, no Azure. Messages name the key and never a value.</summary>
public sealed class HostedConfigurationGuardTests
{
    private const string Fqdn = "ca-aianimalfind-web-dev-sdc2.internal.example.azurecontainerapps.io";

    private static IConfiguration Configuration(params (string Key, string? Value)[] overrides)
    {
        var values = new Dictionary<string, string?>
        {
            ["AllowedHosts"] = Fqdn,
        };
        foreach (var (key, value) in overrides)
        {
            values[key] = value;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static IHostEnvironment Environment(string name)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(name);
        return environment.Object;
    }

    private static void Ensure(IConfiguration configuration, string environment = "Production") =>
        HostedConfigurationGuard.Ensure(configuration, Environment(environment));

    [Fact]
    [Trait("AC", "FEAT-018/US-4/S1")]
    public void CompleteHostedConfiguration_Starts() => Should.NotThrow(() => Ensure(Configuration()));

    [Theory]
    [InlineData("*")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    [InlineData("web.example;*")]
    [InlineData("*:8080")]
    [InlineData("*.io")]
    [InlineData("*.azurecontainerapps.io")]
    [InlineData("app*.example")]
    [Trait("AC", "FEAT-018/US-4/S2")]
    public void AllowedHosts_WildcardOrEmpty_IsRefusedHosted_NamingTheKey(string? value)
    {
        var exception = Should.Throw<StartupConfigurationException>(() => Ensure(Configuration(("AllowedHosts", value))));

        exception.Message.ShouldContain("AllowedHosts");
        exception.Message.ShouldNotContain("web.example");
    }

    [Theory]
    [InlineData("*")]
    [InlineData("")]
    [Trait("AC", "FEAT-018/US-4/S2")]
    public void AllowedHosts_WildcardOrEmpty_IsAcceptedInDevelopment(string value) =>
        Should.NotThrow(() => Ensure(Configuration(("AllowedHosts", value)), "Development"));

    [Fact]
    [Trait("AC", "FEAT-018/US-4/S2")]
    public void AllowedHosts_SeveralNamedHosts_AreAccepted() =>
        Should.NotThrow(() => Ensure(Configuration(("AllowedHosts", "one.example;two.example"))));

    [Fact]
    public void NullArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => HostedConfigurationGuard.Ensure(null!, Environment("Production")));
        Should.Throw<ArgumentNullException>(() => HostedConfigurationGuard.Ensure(Configuration(), null!));
    }
}
