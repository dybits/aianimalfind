using Auth.Api.Hosting;
using Auth.Api.Hosting.KeyVault;
using Auth.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Auth.UnitTests.Hosting;

/// <summary>The Development-only database override (ADR-0032): in-memory configuration, no host, no database, no vault.</summary>
public sealed class DevelopmentDatabaseOverrideTests
{
    private const string VaultValue = "Server=sql.example;Database=auth;Authentication=Active Directory Managed Identity;Encrypt=Strict";
    private const string LocalDb = "Server=(localdb)\\MSSQLLocalDB;Database=aaf_auth_local;Integrated Security=true;TrustServerCertificate=true";
    private const string Key = "Database:DevelopmentConnectionString";

    private static IConfiguration Configuration(string? overrideValue, bool present = true)
    {
        var values = new Dictionary<string, string?> { ["ConnectionStrings:AuthDb"] = VaultValue };
        if (present)
        {
            values[Key] = overrideValue;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static IHostEnvironment Environment(string name)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(name);
        return environment.Object;
    }

    private static ServiceProvider Build(IConfiguration configuration, string environment)
    {
        var services = new ServiceCollection();
        // The same order as Auth.Infrastructure: the vault value is configured first, the override is post-configured.
        services.AddOptions<AuthDatabaseOptions>().Configure(o => o.ConnectionString = configuration.GetConnectionString("AuthDb"));
        services.AddDevelopmentDatabaseOverride(configuration, Environment(environment));
        return services.BuildServiceProvider();
    }

    private static string? Connection(ServiceProvider provider) => provider.GetRequiredService<IOptions<AuthDatabaseOptions>>().Value.ConnectionString;

    [Fact]
    [Trait("AC", "FEAT-019/US-3/S1")]
    public void Development_WithOverride_UsesItInsteadOfTheVaultValue()
    {
        using var provider = Build(Configuration(LocalDb), "Development");

        Connection(provider).ShouldBe(LocalDb);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("AC", "FEAT-019/US-3")]
    public void Development_WithoutOrBlankOverride_KeepsTheVaultValue(string? value)
    {
        using var provider = Build(Configuration(value), "Development");

        Connection(provider).ShouldBe(VaultValue);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [Trait("AC", "FEAT-019/US-3")]
    public void NotDevelopment_OverridePresent_IsNeverApplied(string environment)
    {
        using var provider = Build(Configuration(LocalDb), environment);

        Connection(provider).ShouldBe(VaultValue);
    }

    [Theory]
    [InlineData("Server=(localdb)\\x;User Id=sa;Integrated Security=true")]
    [InlineData("Server=(localdb)\\x;Uid=sa")]
    [InlineData("Server=(localdb)\\x;Password=hunter2-secret")]
    [InlineData("Server=(localdb)\\x;Pwd=hunter2-secret")]
    [Trait("AC", "FEAT-019/US-3")]
    public void Override_WithUserIdOrPassword_FailsStartNamingOnlyTheKey(string value)
    {
        var exception = Should.Throw<StartupConfigurationException>(() => Build(Configuration(value), "Development"));

        exception.Message.ShouldContain(Key);
        exception.Message.ShouldNotContain("hunter2");
        exception.Message.ShouldNotContain("localdb");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-3")]
    public void Override_NotAConnectionString_FailsValueFree()
    {
        var exception = Should.Throw<StartupConfigurationException>(() => Build(Configuration("this is=not;a;valid;;string=hunter2"), "Development"));

        exception.Message.ShouldContain(Key);
        exception.Message.ShouldNotContain("hunter2");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-3")]
    public void Override_IntegratedSecurity_IsAccepted() =>
        Should.NotThrow(() => DevelopmentDatabaseOverride.EnsureCredentialFree(LocalDb));

    [Fact]
    [Trait("AC", "FEAT-019/US-3")]
    public void Key_IsNotAVaultSecret_AndTheAuthDbSecretStaysInTheAllowList()
    {
        AuthSecrets.ConfigurationKeys.ShouldNotContain(Key);
        AuthSecrets.ConfigurationKeys.ShouldContain("ConnectionStrings:AuthDb");
    }

    [Theory]
    [InlineData("x")]
    [InlineData("")]
    [InlineData(LocalDb)]
    [Trait("AC", "FEAT-019/US-3")]
    public void Guard_OutsideDevelopment_KeyPresent_FailsNamingTheKey(string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [Key] = value }).Build();

        var exception = Should.Throw<StartupConfigurationException>(() => HostedConfigurationGuard.Ensure(configuration, Environment("Production")));

        exception.Message.ShouldContain(Key);
        exception.Message.ShouldNotContain("localdb");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-3")]
    public void Guard_OutsideDevelopment_JsonSource_Fails()
    {
        using var json = new MemoryStream("""{ "Database": { "DevelopmentConnectionString": "x" } }"""u8.ToArray());
        var configuration = new ConfigurationBuilder().AddJsonStream(json).Build();

        Should.Throw<StartupConfigurationException>(() => HostedConfigurationGuard.Ensure(configuration, Environment("Production")))
            .Message.ShouldContain(Key);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-3")]
    public void Guard_Development_KeyPresent_Passes() =>
        Should.NotThrow(() => HostedConfigurationGuard.Ensure(Configuration(LocalDb), Environment("Development")));

    [Fact]
    [Trait("AC", "FEAT-019/US-3/S4")]
    public void DevelopmentSettings_HaveALocalDbOverride_WithoutCredentials()
    {
        var configuration = new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory).AddJsonFile("appsettings.Development.json", optional: false).Build();

        var value = configuration[Key];

        value.ShouldNotBeNull();
        value.ShouldContain("(localdb)");
        Should.NotThrow(() => DevelopmentDatabaseOverride.EnsureCredentialFree(value));
        foreach (var word in new[] { "User Id", "Password", "Pwd", "Uid" })
        {
            value.ShouldNotContain(word, Case.Insensitive);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-3")]
    public void BaseSettings_HaveNoOverride()
    {
        var configuration = new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory).AddJsonFile("appsettings.json", optional: false).Build();

        configuration.GetSection(Key).Exists().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-3")]
    public void StartupLog_NamesTheKey_NeverTheValue()
    {
        var logger = new FakeLogger();

        DevelopmentDatabaseOverride.LogActive(logger, Key);

        var entry = logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        entry.Id.Id.ShouldBe(2202);
        entry.Message.ShouldContain(Key);
        entry.Message.ShouldNotContain("Server=");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-3")]
    public void AuthApi_PublishCopy_ExcludesDevelopmentSettings()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
        {
            directory = directory.Parent;
        }

        var csproj = File.ReadAllText(Path.Combine(directory!.FullName, "src", "Services", "Auth", "Auth.Api", "Auth.Api.csproj"));

        csproj.ShouldContain("""<Content Update="appsettings.Development.json" CopyToPublishDirectory="Never" />""");
    }
}
