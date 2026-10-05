using Auth.Infrastructure;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Identity;

public sealed class IdentityOptionsTests
{
    private static ServiceProvider BuildProvider(IDictionary<string, string?>? overrides = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthInfrastructure(TestConfiguration.Build(overrides));
        return services.BuildServiceProvider();
    }

    private static IdentityOptions Resolve(IDictionary<string, string?>? overrides = null)
    {
        using var provider = BuildProvider(overrides);
        return provider.GetRequiredService<IOptions<IdentityOptions>>().Value;
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public void Lockout_Defaults_FiveFailuresFifteenMinutesForNewUsers()
    {
        var options = Resolve();

        options.Lockout.MaxFailedAccessAttempts.ShouldBe(5);
        options.Lockout.DefaultLockoutTimeSpan.ShouldBe(TimeSpan.FromMinutes(15));
        options.Lockout.AllowedForNewUsers.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-6/S1")]
    public void Lockout_Configured_IsTakenFromTheLockoutSection()
    {
        var options = Resolve(new Dictionary<string, string?>
        {
            ["Lockout:MaxFailedAttempts"] = "3",
            ["Lockout:Duration"] = "00:30:00",
        });

        options.Lockout.MaxFailedAccessAttempts.ShouldBe(3);
        options.Lockout.DefaultLockoutTimeSpan.ShouldBe(TimeSpan.FromMinutes(30));
    }

    [Fact]
    [Trait("AC", "US-4/S3")]
    public void User_Options_RequireUniqueEmailAndAcceptAnyEmailCharacters()
    {
        var options = Resolve();

        options.User.RequireUniqueEmail.ShouldBeTrue();
        options.User.AllowedUserNameCharacters.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public void Password_Options_RequireTenCharactersAndLeaveCharacterClassesToThePolicyValidator()
    {
        var options = Resolve();

        options.Password.RequiredLength.ShouldBe(10);
        options.Password.RequireDigit.ShouldBeFalse();
        options.Password.RequireLowercase.ShouldBeFalse();
        options.Password.RequireUppercase.ShouldBeFalse();
        options.Password.RequireNonAlphanumeric.ShouldBeFalse();
    }

    [Theory]
    [InlineData("Lockout:MaxFailedAttempts", "0")]
    [InlineData("Lockout:Duration", "00:00:00")]
    [Trait("AC", "US-6/S1")]
    public void StartupValidation_InvalidLockoutSetting_Fails(string key, string value)
    {
        using var provider = BuildProvider(new Dictionary<string, string?> { [key] = value });

        Should.Throw<OptionsValidationException>(provider.GetRequiredService<IStartupValidator>().Validate);
    }
}
