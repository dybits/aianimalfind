using AIAnimalFind.Observability;
using Azure.Identity;

namespace AIAnimalFind.Observability.UnitTests;

public sealed class TelemetryCredentialFactoryTests
{
    [Fact]
    [Trait("AC", "FEAT-021/US-8/S4")]
    public void Development_uses_the_azure_cli_credential() =>
        TelemetryCredentialFactory.Create(isDevelopment: true).ShouldBeOfType<AzureCliCredential>();

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S1")]
    public void Hosted_environments_use_the_system_assigned_managed_identity()
    {
        var credential = TelemetryCredentialFactory.Create(isDevelopment: false);

        credential.ShouldBeOfType<ManagedIdentityCredential>();
        credential.ShouldNotBeOfType<DefaultAzureCredential>();
    }
}
