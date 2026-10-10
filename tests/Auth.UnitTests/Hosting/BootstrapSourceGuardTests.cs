using System.Text;
using Auth.Api.Hosting;
using Auth.Api.Hosting.KeyVault;
using Microsoft.Extensions.Configuration;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The bootstrap email may be set only by an environment variable or the command line: a configuration file that holds the key
/// (even empty) fails the start with a value-free message. The guard runs before the vault, so the failure is offline.
/// </summary>
public sealed class BootstrapSourceGuardTests
{
    private const string Key = "RoleManagement:BootstrapAdminEmail";
    private const string Secretish = "owner@gmail.com";

    private static IConfigurationRoot Build(Action<IConfigurationBuilder> configure)
    {
        var builder = new ConfigurationBuilder();
        configure(builder);
        return builder.Build();
    }

    private static MemoryStream Json(string json) => new(Encoding.UTF8.GetBytes(json));

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Ensure_KeyInAJsonFile_FailsNamingOnlyTheKeyAndNeverTheValue()
    {
        var configuration = Build(builder => builder.AddJsonStream(Json($$"""{ "RoleManagement": { "BootstrapAdminEmail": "{{Secretish}}" } }""")));

        var exception = Should.Throw<StartupConfigurationException>(() => BootstrapSourceGuard.Ensure(configuration));

        exception.Message.ShouldContain(Key);
        exception.Message.ShouldContain("environment variable");
        exception.Message.ShouldNotContain(Secretish);
        exception.Message.ShouldNotContain("gmail");
        exception.Message.ShouldNotContain("\n");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Ensure_KeyInAJsonFileWithAnEmptyValue_StillFails()
    {
        var configuration = Build(builder => builder.AddJsonStream(Json("""{ "RoleManagement": { "BootstrapAdminEmail": "" } }""")));

        Should.Throw<StartupConfigurationException>(() => BootstrapSourceGuard.Ensure(configuration)).Message.ShouldContain(Key);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Ensure_KeyWrittenInAnotherCaseInAJsonFile_StillFails()
    {
        var configuration = Build(builder => builder.AddJsonStream(Json($$"""{ "rolemanagement": { "bootstrapadminemail": "{{Secretish}}" } }""")));

        Should.Throw<StartupConfigurationException>(() => BootstrapSourceGuard.Ensure(configuration));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Ensure_NamesTheFileWhenTheProviderKnowsItsPath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"auth-guard-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, $$"""{ "RoleManagement": { "BootstrapAdminEmail": "{{Secretish}}" } }""");
        try
        {
            var configuration = Build(builder => builder.AddJsonFile(path, optional: false));

            var exception = Should.Throw<StartupConfigurationException>(() => BootstrapSourceGuard.Ensure(configuration));

            exception.Message.ShouldContain(Path.GetFileName(path));
            exception.Message.ShouldNotContain(Secretish);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Ensure_KeyFromTheCommandLine_Passes()
    {
        var configuration = Build(builder => builder.AddCommandLine([$"--{Key}={Secretish}"]));

        Should.NotThrow(() => BootstrapSourceGuard.Ensure(configuration));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Ensure_KeyFromAnEnvironmentVariable_Passes()
    {
        const string Variable = "RoleManagement__BootstrapAdminEmail";
        var before = Environment.GetEnvironmentVariable(Variable);
        try
        {
            Environment.SetEnvironmentVariable(Variable, Secretish);
            var configuration = Build(builder => builder.AddEnvironmentVariables());

            configuration[Key].ShouldBe(Secretish);
            Should.NotThrow(() => BootstrapSourceGuard.Ensure(configuration));
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, before);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S6")]
    public void Ensure_KeyAbsentEverywhere_Passes()
    {
        var configuration = Build(builder => builder.AddJsonStream(Json("""{ "Lockout": { "MaxFailedAttempts": 5 } }""")));

        Should.NotThrow(() => BootstrapSourceGuard.Ensure(configuration));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Ensure_KeyFromMemoryConfiguration_IsNotAFileAndPasses()
    {
        var configuration = Build(builder => builder.AddInMemoryCollection(new Dictionary<string, string?> { [Key] = Secretish }));

        Should.NotThrow(() => BootstrapSourceGuard.Ensure(configuration));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Ensure_KeyInAFileAndOnTheCommandLine_StillFailsBecauseTheFileHoldsIt()
    {
        var configuration = Build(builder => builder
            .AddJsonStream(Json($$"""{ "RoleManagement": { "BootstrapAdminEmail": "{{Secretish}}" } }"""))
            .AddCommandLine([$"--{Key}={Secretish}"]));

        Should.Throw<StartupConfigurationException>(() => BootstrapSourceGuard.Ensure(configuration));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Ensure_ChainedConfigurationOverAJsonFile_Fails()
    {
        var inner = Build(builder => builder.AddJsonStream(Json($$"""{ "RoleManagement": { "BootstrapAdminEmail": "{{Secretish}}" } }""")));
        var configuration = Build(builder => builder.AddConfiguration(inner));

        var exception = Should.Throw<StartupConfigurationException>(() => BootstrapSourceGuard.Ensure(configuration));

        exception.Message.ShouldContain(Key);
        exception.Message.ShouldContain("ChainedConfigurationProvider");
        exception.Message.ShouldNotContain(Secretish);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Ensure_AVaultLikeProviderAddedAfterTheFirstCheck_HoldingTheKey_FailsWithoutTheValue()
    {
        var builder = new ConfigurationBuilder().AddCommandLine([]);
        var configuration = builder.Build();
        Should.NotThrow(() => BootstrapSourceGuard.Ensure(configuration));

        // What AddAuthKeyVault does: a provider that is neither environment, command line nor memory, added last.
        var withVault = new ConfigurationBuilder().AddCommandLine([]).Add(new VaultLikeSource(Key, Secretish)).Build();

        var exception = Should.Throw<StartupConfigurationException>(() => BootstrapSourceGuard.Ensure(withVault));
        exception.Message.ShouldContain(Key);
        exception.Message.ShouldContain(nameof(VaultLikeProvider));
        exception.Message.ShouldNotContain(Secretish);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Ensure_AVaultLikeProviderWithoutTheKey_Passes()
    {
        var withVault = new ConfigurationBuilder().AddCommandLine([]).Add(new VaultLikeSource("Jwt:SigningKey:PrivateKeyPem", "x")).Build();

        Should.NotThrow(() => BootstrapSourceGuard.Ensure(withVault));
    }

    private sealed class VaultLikeSource(string key, string value) : IConfigurationSource
    {
        public IConfigurationProvider Build(IConfigurationBuilder builder) => new VaultLikeProvider(key, value);
    }

    private sealed class VaultLikeProvider(string key, string value) : ConfigurationProvider
    {
        public override void Load() => Data[key] = value;
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Ensure_RealWebApplicationBuilderWithTheKeyOnTheCommandLine_Passes()
    {
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder([$"--{Key}={Secretish}"]);

        Should.NotThrow(() => BootstrapSourceGuard.Ensure(builder.Configuration));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void StartupFailureReporter_StartupConfigurationException_IsAOneLineValueFreeFailure()
    {
        var configuration = Build(builder => builder.AddJsonStream(Json($$"""{ "RoleManagement": { "BootstrapAdminEmail": "{{Secretish}}" } }""")));
        var exception = Should.Throw<StartupConfigurationException>(() => BootstrapSourceGuard.Ensure(configuration));

        StartupFailureReporter.TryDescribe(exception, out var message).ShouldBeTrue();

        message.ShouldBe(exception.Message);
        message.ShouldNotContain(Secretish);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void StartupConfigurationException_Constructors_KeepTheirMessage()
    {
        new StartupConfigurationException().Message.ShouldNotBeNullOrWhiteSpace();
        new StartupConfigurationException("a message").Message.ShouldBe("a message");
        new StartupConfigurationException("a message", new InvalidOperationException()).InnerException.ShouldBeOfType<InvalidOperationException>();
    }
}
