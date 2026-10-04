using Auth.Infrastructure;
using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Persistence;

public sealed class StartupConfigurationTests
{
    private static ServiceProvider BuildProvider(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddAuthInfrastructure(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    [Trait("AC", "US-2/S5")]
    public void StartupValidation_ConnectionStringMissing_ThrowsNamingTheKey()
    {
        using var provider = BuildProvider([]);

        var validator = provider.GetRequiredService<IStartupValidator>();

        var exception = Should.Throw<OptionsValidationException>(validator.Validate);
        exception.Message.ShouldContain("ConnectionStrings:AuthDb");
    }

    [Fact]
    [Trait("AC", "US-2/S5")]
    public void StartupValidation_ConnectionStringPresent_DoesNotThrow()
    {
        using var provider = BuildProvider(new() { ["ConnectionStrings:AuthDb"] = "Server=tcp:db.example,1433;Database=auth" });

        var validator = provider.GetRequiredService<IStartupValidator>();

        Should.NotThrow(validator.Validate);
    }

    [Fact]
    [Trait("AC", "US-2/S3")]
    public void AuthDbContext_Created_UsesAuthSchemaAndSqlServer()
    {
        using var provider = BuildProvider(new() { ["ConnectionStrings:AuthDb"] = "Server=tcp:db.example,1433;Database=auth" });
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        context.Model.GetDefaultSchema().ShouldBe(AuthDbContext.Schema);
        context.Database.ProviderName.ShouldBe("Microsoft.EntityFrameworkCore.SqlServer");
    }
}
