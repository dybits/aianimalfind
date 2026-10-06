using Auth.Infrastructure;
using Auth.Infrastructure.Persistence;
using Auth.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Persistence;

public sealed class StartupConfigurationTests
{
    private static ServiceProvider BuildProvider(Dictionary<string, string?>? overrides = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthInfrastructure(TestConfiguration.Build(overrides));
        return services.BuildServiceProvider();
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    [Trait("AC", "FEAT-002/US-1/S4")]
    public void StartupValidation_ConnectionStringMissing_ThrowsNamingTheKey()
    {
        using var provider = BuildProvider(new() { ["ConnectionStrings:AuthDb"] = null });

        var validator = provider.GetRequiredService<IStartupValidator>();

        var exception = Should.Throw<OptionsValidationException>(validator.Validate);
        exception.Message.ShouldContain("ConnectionStrings:AuthDb");
        exception.Message.ShouldContain("ConnectionStrings--AuthDb");
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    [Trait("AC", "FEAT-002/US-1/S4")]
    public void StartupValidation_SigningKeyMissing_ThrowsNamingTheKeyAndNoValue()
    {
        using var provider = BuildProvider(new() { ["Jwt:SigningKey:PrivateKeyPem"] = null });

        var validator = provider.GetRequiredService<IStartupValidator>();

        var exception = Should.Throw<OptionsValidationException>(validator.Validate);
        exception.Message.ShouldContain("Jwt:SigningKey:PrivateKeyPem");
        exception.Message.ShouldContain("Jwt--SigningKey--PrivateKeyPem");
        exception.Message.ShouldNotContain("BEGIN");
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void StartupValidation_SigningKeyInvalid_ThrowsWithoutEchoingTheKey()
    {
        using var provider = BuildProvider(new() { ["Jwt:SigningKey:PrivateKeyPem"] = "NOT-A-REAL-KEY-SENTINEL" });

        var validator = provider.GetRequiredService<IStartupValidator>();

        var exception = Should.Throw<OptionsValidationException>(validator.Validate);
        exception.Message.ShouldContain("Jwt:SigningKey:PrivateKeyPem");
        exception.Message.ShouldNotContain("SENTINEL");
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void StartupValidation_CompleteConfiguration_DoesNotThrow()
    {
        using var provider = BuildProvider();

        var validator = provider.GetRequiredService<IStartupValidator>();

        Should.NotThrow(validator.Validate);
    }

    [Fact]
    [Trait("AC", "US-2/S3")]
    public void AuthDbContext_Created_UsesAuthSchemaAndSqlServer()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        context.Model.GetDefaultSchema().ShouldBe(AuthDbContext.Schema);
        context.Database.ProviderName.ShouldBe("Microsoft.EntityFrameworkCore.SqlServer");
    }

    [Fact]
    [Trait("AC", "US-2/S3")]
    public void AuthDbContext_Created_KeepsTheMigrationHistoryInTheAuthSchema()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        var script = context.GetService<IHistoryRepository>().GetCreateScript();

        script.ShouldContain("[auth].[__EFMigrationsHistory]");
    }
}
