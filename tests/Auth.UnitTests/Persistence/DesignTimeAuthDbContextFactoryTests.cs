using Auth.Infrastructure;
using Auth.Infrastructure.Persistence;
using Auth.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.UnitTests.Persistence;

/// <summary>
/// The design-time factory lets EF tooling create the context without the host: no configuration, no Key Vault, no Azure,
/// no network. Its model and migrations configuration must be the runtime ones.
/// </summary>
public sealed class DesignTimeAuthDbContextFactoryTests
{
    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void CreateDbContext_NoConfigurationAtAll_BuildsAContextWithThePlaceholderConnectionString()
    {
        using var context = new DesignTimeAuthDbContextFactory().CreateDbContext([]);

        // The SQL client normalises the text; the placeholder host and database are what matters.
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(context.Database.GetConnectionString());
        connection.DataSource.ShouldBe("(design-time)");
        connection.InitialCatalog.ShouldBe("auth");
        connection.UserID.ShouldBeEmpty();
        connection.Password.ShouldBeEmpty();
        context.Database.IsSqlServer().ShouldBeTrue();
        context.Model.FindEntityType(typeof(Auth.Infrastructure.Identity.AppUser)).ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void PlaceholderConnectionString_HoldsNoCredentialsAndNoRealServer()
    {
        var text = DesignTimeAuthDbContextFactory.PlaceholderConnectionString;

        text.ShouldNotContain("Password", Case.Insensitive);
        text.ShouldNotContain("User Id", Case.Insensitive);
        text.ShouldNotContain("database.windows.net", Case.Insensitive);
        text.ShouldNotContain("Authentication", Case.Insensitive);
        text.ShouldContain("(design-time)");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void CreateDbContext_Model_EqualsTheRuntimeModelAndHasNoPendingChanges()
    {
        using var design = new DesignTimeAuthDbContextFactory().CreateDbContext([]);
        using var provider = new ServiceCollection().AddLogging().AddAuthInfrastructure(TestConfiguration.Build()).BuildServiceProvider();
        using var scope = provider.CreateScope();
        using var runtime = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        var differ = design.GetService<IMigrationsModelDiffer>();
        var differences = differ.GetDifferences(
            runtime.GetService<IDesignTimeModel>().Model.GetRelationalModel(),
            design.GetService<IDesignTimeModel>().Model.GetRelationalModel());

        differences.ShouldBeEmpty();
        design.Database.HasPendingModelChanges().ShouldBe(runtime.Database.HasPendingModelChanges());
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void CreateDbContext_MigrationsHistoryTable_IsInTheServiceSchemaLikeAtRuntime()
    {
        using var design = new DesignTimeAuthDbContextFactory().CreateDbContext([]);
        using var provider = new ServiceCollection().AddLogging().AddAuthInfrastructure(TestConfiguration.Build()).BuildServiceProvider();
        using var scope = provider.CreateScope();
        using var runtime = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        var designHistory = design.GetService<IHistoryRepository>();
        var runtimeHistory = runtime.GetService<IHistoryRepository>();

        designHistory.GetCreateScript().ShouldContain("[auth].[__EFMigrationsHistory]");
        designHistory.GetCreateScript().ShouldBe(runtimeHistory.GetCreateScript());
        design.GetService<IMigrationsAssembly>().Migrations.Keys.ShouldBe(runtime.GetService<IMigrationsAssembly>().Migrations.Keys);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void CreateDbContext_NeverOpensAConnection()
    {
        using var context = new DesignTimeAuthDbContextFactory().CreateDbContext([]);

        // Creating the context, reading its model and the migration list must not connect: the server name does not exist.
        _ = context.GetService<IDesignTimeModel>().Model;
        _ = context.Database.GetMigrations().ToList();
        context.Database.GetDbConnection().State.ShouldBe(System.Data.ConnectionState.Closed);
    }
}
