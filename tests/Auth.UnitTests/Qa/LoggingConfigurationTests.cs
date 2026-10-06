using Microsoft.Extensions.Configuration;

namespace Auth.UnitTests.Qa;

/// <summary>
/// QA iteration 2 (D-3): the committed <c>appsettings.json</c> keeps the EF categories that print SQL exceptions out of
/// the log in every environment, because the SqlException text of a unique-key violation contains the email address.
/// Only the committed settings file is read (it is copied next to the test assembly); no user-secrets, no Key Vault, no environment.
/// </summary>
public sealed class LoggingConfigurationTests
{
    private static IConfiguration Load(string file) =>
        new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile(file, optional: false)
            .Build();

    [Theory]
    [InlineData("Microsoft.EntityFrameworkCore.Update")]
    [InlineData("Microsoft.EntityFrameworkCore.Database.Command")]
    [Trait("AC", "US-5/S6")]
    [Trait("AC", "BR-11")]
    public void Appsettings_EfCategoriesThatPrintDatabaseExceptions_AreSwitchedOff(string category)
    {
        Load("appsettings.json")[$"Logging:LogLevel:{category}"].ShouldBe("None");
    }

    [Fact]
    public void Appsettings_EfTransientRetryEvents_AreNotLoggedAtInformation()
    {
        // CoreEventId.ExecutionStrategyRetrying (10404) is logged at Information in the Infrastructure category, with the full
        // SqlException stack trace; a paused serverless database makes it appear on every first start.
        Load("appsettings.json")["Logging:LogLevel:Microsoft.EntityFrameworkCore.Infrastructure"].ShouldBe("Warning");
    }

    [Fact]
    public void AppsettingsDevelopment_DoesNotLowerTheEfInfrastructureLevelAgain()
    {
        Load("appsettings.Development.json")["Logging:LogLevel:Microsoft.EntityFrameworkCore.Infrastructure"].ShouldBeNull();
    }

    [Theory]
    [InlineData("Microsoft.EntityFrameworkCore.Update")]
    [InlineData("Microsoft.EntityFrameworkCore.Database.Command")]
    [Trait("AC", "US-5/S6")]
    [Trait("AC", "BR-11")]
    public void AppsettingsDevelopment_DoesNotSwitchTheEfCategoriesBackOn(string category)
    {
        Load("appsettings.Development.json")[$"Logging:LogLevel:{category}"].ShouldBeNull();
    }
}
