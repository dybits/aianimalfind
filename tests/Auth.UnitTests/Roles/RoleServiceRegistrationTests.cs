using Auth.Infrastructure;
using Auth.Infrastructure.Roles;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Roles;

/// <summary>The role services and the bootstrap option are registered by <c>AddAuthInfrastructure</c> and validated at start.</summary>
public sealed class RoleServiceRegistrationTests
{
    private static ServiceProvider Build(Dictionary<string, string?>? overrides = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthInfrastructure(TestConfiguration.Build(overrides));
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S1")]
    public void AddAuthInfrastructure_RegistersTheRoleServicesAsScopedWithTheirDatabaseImplementations()
    {
        using var provider = Build();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<ICurrentRoleReader>().GetType().Name.ShouldBe("EfCurrentRoleReader");
        scope.ServiceProvider.GetRequiredService<IRoleMembershipRepository>().GetType().Name.ShouldBe("EfRoleMembershipRepository");
        scope.ServiceProvider.GetRequiredService<IUserDirectory>().GetType().Name.ShouldBe("EfUserDirectory");
        scope.ServiceProvider.GetRequiredService<IRoleManagementService>().ShouldBeOfType<RoleManagementService>();
        scope.ServiceProvider.GetRequiredService<IBootstrapAdminRule>().ShouldBeOfType<BootstrapAdminRule>();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S6")]
    public void AddAuthInfrastructure_NoBootstrapEmailConfigured_StartsAndTheBootstrapIsOff()
    {
        using var provider = Build();

        Should.NotThrow(provider.GetRequiredService<IStartupValidator>().Validate);
        provider.GetRequiredService<IOptions<BootstrapAdminOptions>>().Value.NormalizedEmail.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S1")]
    public void AddAuthInfrastructure_ValidBootstrapEmailFromConfiguration_IsReadAndNormalised()
    {
        using var provider = Build(new() { ["RoleManagement:BootstrapAdminEmail"] = "Owner@Gmail.com" });

        Should.NotThrow(provider.GetRequiredService<IStartupValidator>().Validate);
        provider.GetRequiredService<IOptions<BootstrapAdminOptions>>().Value.NormalizedEmail.ShouldBe("owner@gmail.com");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-7/S8")]
    public void StartupValidation_InvalidBootstrapEmail_FailsNamingTheKeyAndNeverTheValue()
    {
        using var provider = Build(new() { ["RoleManagement:BootstrapAdminEmail"] = "not an address" });

        var exception = Should.Throw<OptionsValidationException>(provider.GetRequiredService<IStartupValidator>().Validate);

        exception.Message.ShouldContain("RoleManagement:BootstrapAdminEmail");
        exception.Message.ShouldNotContain("not an address");
    }
}
