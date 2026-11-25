using Auth.Api.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Moq;

namespace Auth.UnitTests.Hosting;

/// <summary>Start-up guards of a hosted run (FEAT-018, ADR-0028): in-memory configuration, no host, no Azure. Messages name the key and never a value.</summary>
public sealed class HostedConfigurationGuardTests
{
    private const string Fqdn = "ca-aianimalfind-auth-dev-sdc2.internal.example.azurecontainerapps.io";

    private static IConfiguration Configuration(params (string Key, string? Value)[] overrides)
    {
        var values = new Dictionary<string, string?>
        {
            ["AllowedHosts"] = Fqdn,
            ["Jwt:Issuer"] = "https://ca-aianimalfind-auth-dev-sdc2.internal.example.azurecontainerapps.io",
            ["ConnectionStrings:AuthDb"] = "Server=sql.example;Database=auth;Authentication=Active Directory Managed Identity;Encrypt=Strict",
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

    private const string ManagedIdentity = "Server=sql.example;Database=auth;Authentication=Active Directory Managed Identity;Encrypt=Strict;Connect Timeout=60";

    [Theory]
    [InlineData("Server=sql.example;Database=auth;Authentication=Active Directory Default;Encrypt=Strict")]
    [InlineData("Server=sql.example;Database=auth;Encrypt=Strict")]
    [InlineData("Server=sql.example;Database=auth;User ID=sa;Password=hunter2-secret;Encrypt=Strict")]
    [InlineData("Server=sql.example;Database=auth;Authentication=Active Directory Managed Identity;User ID=00000000-0000-0000-0000-000000000000")]
    [InlineData("Server=sql.example;Database=auth;Authentication=Active Directory Managed Identity;Password=hunter2-secret")]
    [InlineData("Server=sql.example;Database=auth;Integrated Security=true")]
    [Trait("AC", "FEAT-018/US-5/S4")]
    public void SqlConnection_NotManagedIdentityOrWithACredential_IsRefusedHosted_WithoutPrintingTheValue(string connection)
    {
        var exception = Should.Throw<StartupConfigurationException>(() => Ensure(Configuration(("ConnectionStrings:AuthDb", connection))));

        exception.Message.ShouldContain("ConnectionStrings:AuthDb");
        exception.Message.ShouldNotContain("hunter2");
        exception.Message.ShouldNotContain("sql.example");
        exception.Message.ShouldNotContain("sa;");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-5/S4")]
    public void SqlConnection_ManagedIdentity_IsAccepted() =>
        Should.NotThrow(() => Ensure(Configuration(("ConnectionStrings:AuthDb", ManagedIdentity))));

    [Fact]
    [Trait("AC", "FEAT-018/US-5/S4")]
    public void SqlConnection_NotAConnectionString_IsRefused_WithoutPrintingTheValue()
    {
        var exception = Should.Throw<StartupConfigurationException>(() => Ensure(Configuration(("ConnectionStrings:AuthDb", "this is=not;a;valid;;string=hunter2"))));

        exception.Message.ShouldContain("ConnectionStrings:AuthDb");
        exception.Message.ShouldNotContain("hunter2");
    }

    [Theory]
    [InlineData("Server=sql.example;Database=auth;Authentication=Active Directory Default;Encrypt=Strict")]
    [InlineData("Server=(localdb)\\MSSQLLocalauth;Database=auth;Integrated Security=true")]
    [Trait("AC", "FEAT-018/US-5/S4")]
    public void SqlConnection_AnythingIsAcceptedInDevelopment(string connection) =>
        Should.NotThrow(() => Ensure(Configuration(("ConnectionStrings:AuthDb", connection)), "Development"));

    [Fact]
    [Trait("AC", "FEAT-018/US-5/S4")]
    public void SqlConnection_Missing_IsLeftToTheOptionsValidation() =>
        Should.NotThrow(() => Ensure(Configuration(("ConnectionStrings:AuthDb", null))));

    [Theory]
    [InlineData("http://auth.example")]
    [InlineData("auth.example")]
    [InlineData("")]
    [Trait("AC", "FEAT-018/US-4/S3")]
    public void JwtIssuer_NotAnAbsoluteHttpsUrl_IsRefusedHosted_NamingTheKey(string issuer)
    {
        var exception = Should.Throw<StartupConfigurationException>(() => Ensure(Configuration(("Jwt:Issuer", issuer))));

        exception.Message.ShouldContain("Jwt:Issuer");
        exception.Message.ShouldNotContain("auth.example");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-4/S3")]
    public void JwtIssuer_IsNotCheckedInDevelopment() =>
        Should.NotThrow(() => Ensure(Configuration(("Jwt:Issuer", "http://localhost:5101")), "Development"));
}
