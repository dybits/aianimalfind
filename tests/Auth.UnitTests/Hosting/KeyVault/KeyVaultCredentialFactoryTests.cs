using Auth.Api.Hosting.KeyVault;
using Microsoft.Extensions.Hosting;
using Moq;

namespace Auth.UnitTests.Hosting.KeyVault;

/// <summary>
/// The plan is what the credential chain contains. <c>Create</c> maps it one to one to SDK credentials; it is not
/// constructed here (no real credential in a unit test) and is covered by review and the manual checks M4d and M4f.
/// </summary>
public sealed class KeyVaultCredentialFactoryTests
{
    private static IHostEnvironment Environment(string name) => Mock.Of<IHostEnvironment>(e => e.EnvironmentName == name);

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S1")]
    [Trait("AC", "FEAT-002/US-1/S8")]
    public void Plan_Development_IsTheAzureCliOnly()
    {
        KeyVaultCredentialFactory.Plan(Environment(Environments.Development))
            .ShouldBe([KeyVaultCredentialKind.AzureCli]);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("QA")]
    [InlineData("")]
    [Trait("AC", "FEAT-002/US-1/S1")]
    [Trait("AC", "FEAT-002/US-1/S8")]
    public void Plan_AnyOtherEnvironment_IsTheAzureCliThenTheSystemAssignedManagedIdentity(string environment)
    {
        KeyVaultCredentialFactory.Plan(Environment(environment))
            .ShouldBe([KeyVaultCredentialKind.AzureCli, KeyVaultCredentialKind.ManagedIdentitySystemAssigned]);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S8")]
    public void CredentialKinds_AreExactlyTheTwoAllowedOnes_SoANewKindIsADecision()
    {
        Enum.GetNames<KeyVaultCredentialKind>()
            .ShouldBe(["AzureCli", "ManagedIdentitySystemAssigned"], ignoreOrder: true);
    }

    [Fact]
    public void Plan_NullEnvironment_Throws()
    {
        Should.Throw<ArgumentNullException>(() => KeyVaultCredentialFactory.Plan(null!));
    }
}
