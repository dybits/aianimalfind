using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>Bicep structure of the rollout identity's rights (FEAT-020 T2, ADR-0033). Text checks only.</summary>
public sealed class ContainerAppImageDeployerRoleTests
{
    [Fact]
    [Trait("AC", "FEAT-020/US-4/S1")]
    public void AssignmentsModule_ScopesToTheFourAppsAndTheEnvironment_AndHasNoRoleWriteRights()
    {
        var text = RepositoryFiles.Read("infra/modules/containerAppImageDeployerAssignments.bicep");
        var main = RepositoryFiles.Read("infra/main.bicep");

        // one loop over the app names (auth, main, gateway, web) + one environment assignment
        Regex.Count(text, @"scope: apps\[i\]").ShouldBe(1);
        Regex.Count(text, @"scope: environment\b").ShouldBe(1);
        Regex.Count(main, @"appNames: \[authAppName, mainAppName, gatewayAppName, webAppName\]").ShouldBe(1);
        text.ShouldNotContain("roleAssignments/write");
        text.ShouldNotContain("resourceGroup()");
        text.ShouldNotContain("scope: subscription");
        Regex.Count(text, @"principalType: 'ServicePrincipal'").ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S3")]
    public void MainBicep_DefinesNoRole_AndTakesRoleIdsFromTheReferenceModule()
    {
        var main = RepositoryFiles.Read("infra/main.bicep");

        main.ShouldNotContain("Microsoft.Authorization/roleDefinitions@");
        main.ShouldNotContain("modules/acsEmailSenderRole.bicep");
        File.Exists(Path.Combine(RepositoryFiles.Root, "infra/modules/acsEmailSenderRole.bicep")).ShouldBeFalse();
        main.ShouldContain("roleDefinitionId: customRoles.outputs.imageDeployerRoleId");
        Regex.Count(main, @"senderRoleDefinitionId: customRoles\.outputs\.acsEmailSenderRoleId").ShouldBe(2);
        main.ShouldContain("principalId: pipelineIdentity.outputs.principalId");
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S3")]
    public void CustomRoleIds_DeclaresNoResource_AndKeepsTheAcsRoleIdExpression()
    {
        var text = RepositoryFiles.Read("infra/modules/customRoleIds.bicep");

        Regex.IsMatch(text, @"(?m)^resource ").ShouldBeFalse();
        text.ShouldContain("guid(subscription().id, resourceGroupName, acsEmailSenderName)");
        text.ShouldContain("var acsEmailSenderName = 'AIAnimalFind ACS Email Sender'");
    }
}
