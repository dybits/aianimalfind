using Main.Infrastructure.Identity;
using Main.Infrastructure.Storage;
using Microsoft.Extensions.Hosting;
using Moq;

namespace Main.UnitTests.Storage;

/// <summary>ADR-0008 and ADR-0012 section 5: an explicit credential chain, never the SDK's default credential.</summary>
public sealed class AzureCredentialFactoryTests
{
    private static IHostEnvironment Environment(string name)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(name);
        return environment.Object;
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void Plan_Development_IsTheAzureCliOnly()
    {
        AzureCredentialFactory.Plan(Environment(Environments.Development)).ShouldBe([AzureCredentialKind.AzureCli]);
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Test")]
    public void Plan_AnyOtherEnvironment_IsTheCliThenTheSystemAssignedManagedIdentity(string environment)
    {
        AzureCredentialFactory.Plan(Environment(environment)).ShouldBe([AzureCredentialKind.AzureCli, AzureCredentialKind.ManagedIdentitySystemAssigned]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void Plan_NeverContainsAnythingElse()
    {
        Enum.GetValues<AzureCredentialKind>().ShouldBe([AzureCredentialKind.AzureCli, AzureCredentialKind.ManagedIdentitySystemAssigned]);
    }

    [Fact]
    public void Plan_NullEnvironment_Throws()
    {
        Should.Throw<ArgumentNullException>(() => AzureCredentialFactory.Plan(null!));
    }

    [Fact]
    public void ClientOptions_BoundTheRetriesAndTheNetworkTimeout()
    {
        var options = BlobPhotoStoreFactory.ClientOptions();

        options.Retry.MaxRetries.ShouldBe(3);
        options.Retry.NetworkTimeout.ShouldBe(TimeSpan.FromSeconds(30));
        options.Retry.Mode.ShouldBe(Azure.Core.RetryMode.Exponential);
    }
}
