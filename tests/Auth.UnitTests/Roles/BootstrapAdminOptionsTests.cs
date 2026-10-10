using Auth.Infrastructure.Roles;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Roles;

/// <summary>The bootstrap email option and its validation: personal data, never repeated in a failure message.</summary>
public sealed class BootstrapAdminOptionsTests
{
    private static ValidateOptionsResult Validate(string? email) =>
        new BootstrapAdminOptionsValidator().Validate(null, new BootstrapAdminOptions { BootstrapAdminEmail = email });

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("owner@gmail.com")]
    [InlineData("Owner@Example.COM")]
    [Trait("AC", "FEAT-003/US-7/S6")]
    public void Validate_EmptyOrOneAddress_Passes(string? email)
    {
        Validate(email).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("@gmail.com")]
    [InlineData("owner@")]
    [InlineData("a@b@gmail.com")]
    [InlineData("own er@gmail.com")]
    [InlineData("owner@gmail.com​")]
    [InlineData("owner\n@gmail.com")]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Validate_NotOneAddress_FailsAndTheMessageNamesTheKeyButNeverTheValue(string email)
    {
        var result = Validate(email);

        result.Failed.ShouldBeTrue();
        var message = result.FailureMessage!;
        message.ShouldContain("RoleManagement:BootstrapAdminEmail");
        message.ShouldNotContain(email.Trim());
        message.ShouldNotContain("owner");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Validate_LongerThan254Characters_FailsWithoutRepeatingIt()
    {
        var email = new string('a', 250) + "@x.io";

        var result = Validate(email);

        result.Failed.ShouldBeTrue();
        result.FailureMessage!.ShouldNotContain("aaaa");
        Validate(new string('a', 248) + "@x.io").Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public void NormalizedEmail_IsTheStoredFormOrNullWhenOff()
    {
        new BootstrapAdminOptions { BootstrapAdminEmail = "  Owner@Gmail.COM " }.NormalizedEmail.ShouldBe("owner@gmail.com");
        new BootstrapAdminOptions { BootstrapAdminEmail = " " }.NormalizedEmail.ShouldBeNull();
        new BootstrapAdminOptions().NormalizedEmail.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void Key_IsRoleManagementBootstrapAdminEmail()
    {
        BootstrapAdminOptions.ConfigurationKey.ShouldBe("RoleManagement:BootstrapAdminEmail");
        BootstrapAdminOptions.SectionName.ShouldBe("RoleManagement");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public void Options_BoundFromEnvironmentStyleConfiguration_ReadTheKey()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["RoleManagement:BootstrapAdminEmail"] = "owner@gmail.com" })
            .Build();
        var services = new ServiceCollection();
        services.AddOptions<BootstrapAdminOptions>().Bind(configuration.GetSection(BootstrapAdminOptions.SectionName));
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IOptions<BootstrapAdminOptions>>().Value.BootstrapAdminEmail.ShouldBe("owner@gmail.com");
    }
}
