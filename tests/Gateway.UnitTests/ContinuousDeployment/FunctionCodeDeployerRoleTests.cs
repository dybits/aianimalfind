using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>Bicep structure of the rollout identity's function deploy rights (FEAT-023 T13-T15, ADR-0035). Text checks only: nothing is deployed.</summary>
public sealed class FunctionCodeDeployerRoleTests
{
    private const string BlobDataReader = "2a2b9908-6ea1-4ae2-8e65-a410df84e7d1";

    private static string Access => RepositoryFiles.Read("infra/pipeline-access.bicep");

    private static string Assignments => RepositoryFiles.Read("infra/modules/functionCodeDeployerAssignments.bicep");

    private static string Main => RepositoryFiles.Read("infra/main.bicep");

    [Fact]
    [Trait("AC", "FEAT-023/US-6/S1")]
    public void Role_HasExactlyTheFourActions_AndNoDataActionsNotActionsWildcardOrWriteRights()
    {
        var block = Regex.Match(Access, @"resource functionCodeDeployerRole '[^']+' = \{.*?\r?\n\}", RegexOptions.Singleline).Value;
        block.ShouldNotBeEmpty();
        var actions = Regex.Match(block, @"actions: \[(.*?)\]", RegexOptions.Singleline).Groups[1].Value;
        var list = Regex.Matches(actions, @"'([^']+)'").Select(m => m.Groups[1].Value).ToList();

        list.ShouldBe(
        [
            "Microsoft.Web/sites/Read",
            "Microsoft.Web/sites/publish/Action",
            "microsoft.web/sites/functions/read",
            "Microsoft.Web/sites/host/properties/read",
        ]);
        block.ShouldContain("dataActions: []");
        block.ShouldContain("notActions: []");
        block.ShouldContain("notDataActions: []");
        block.ShouldContain("resourceGroupScope");
        block.ShouldContain("type: 'CustomRole'");
        foreach (var forbidden in new[] { "*", "listkeys", "config", "restart", "write", "delete", "Microsoft.Authorization", "slots", "deploymentStatus" })
        {
            list.ShouldAllBe(a => !a.Contains(forbidden, StringComparison.OrdinalIgnoreCase), forbidden);
        }

        block.ShouldContain("name: functionCodeDeployerRoleGuid");
        Access.ShouldContain("var functionCodeDeployerRoleGuid = guid(subscription().id, resourceGroupName, functionCodeDeployerRoleName)");
        Access.ShouldContain("var functionCodeDeployerRoleName = 'AIAnimalFind Function Code Deployer'");
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-6/S1")]
    public void CustomRoleIds_ExposesTheFunctionRoleWithTheSameNameAndIdExpression()
    {
        var ids = RepositoryFiles.Read("infra/modules/customRoleIds.bicep");

        ids.ShouldContain("var functionCodeDeployerName = 'AIAnimalFind Function Code Deployer'");
        ids.ShouldContain("output functionCodeDeployerRoleId string = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', guid(subscription().id, resourceGroupName, functionCodeDeployerName))");
        ids.ShouldContain("output functionCodeDeployerRoleGuid string = guid(subscription().id, resourceGroupName, functionCodeDeployerName)");
        Regex.IsMatch(ids, @"(?m)^resource ").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-6/S2")]
    public void AssignmentsModule_HasExactlyTwoAssignments_TheSiteAndTheContainer_AndNothingWider()
    {
        var text = Assignments;

        Regex.Count(text, @"Microsoft\.Authorization/roleAssignments@").ShouldBe(2);
        Regex.Count(text, @"scope: site\b").ShouldBe(1);
        Regex.Count(text, @"scope: account::blobService::container\b").ShouldBe(1);
        Regex.Count(text, @"principalType: 'ServicePrincipal'").ShouldBe(2);
        text.ShouldNotContain("resourceGroup()");
        text.ShouldNotContain("scope: subscription");
        text.ShouldNotContain("roleAssignments/write");
        Regex.IsMatch(text, @"scope: account\s*$", RegexOptions.Multiline).ShouldBeFalse();
        // the role of the site assignment comes in as a parameter (the custom role); the only literal role is Storage Blob Data Reader
        text.ShouldContain("roleDefinitionId: roleDefinitionId");
        Regex.Count(text, @"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}").ShouldBe(1);
        text.ShouldContain($"var blobDataReaderRoleId = '{BlobDataReader}'");
        text.ShouldContain("param containerName string");
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-6/S2")]
    public void MainBicep_WiresTheModuleToTheRolloutIdentity_WithTheContainerThatTheStorageModuleCreates()
    {
        var wiring = Regex.Match(Main, @"module functionCodeDeployer 'modules/functionCodeDeployerAssignments\.bicep' = \{.*?\r?\n\}", RegexOptions.Singleline).Value;

        wiring.ShouldNotBeEmpty();
        wiring.ShouldContain("name: 'role-functiondeployer-${env}-${suffix}'");
        wiring.ShouldContain("scope: rg");
        wiring.ShouldContain("aiFunction");
        wiring.ShouldContain("aiHostStorage");
        wiring.ShouldContain("functionAppName: aiFunctionName");
        wiring.ShouldContain("hostStorageAccountName: aiHostStorageName");
        wiring.ShouldContain("principalId: pipelineIdentity.outputs.principalId");
        wiring.ShouldContain("principalResourceId: pipelineIdentityId");
        wiring.ShouldContain("roleDefinitionId: customRoles.outputs.functionCodeDeployerRoleId");
        wiring.ShouldContain("containerName: 'deploymentpackage'");
        RepositoryFiles.Read("infra/modules/functionStorage.bicep").ShouldContain("'deploymentpackage'");
        Main.ShouldNotContain("Microsoft.Authorization/roleDefinitions@");
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-6/S3")]
    public void BlobDataReader_IsInTheRolloutList_AndAssignedOnlyInTheContainerScopedModule()
    {
        var rolloutList = Regex.Match(Access, @"var rolloutRoleList = '([^\r\n]*)'").Groups[1].Value;
        rolloutList.ShouldContain(BlobDataReader);
        rolloutList.Split(',').Select(x => x.Trim()).ToList().ShouldBe(["8311e382-0749-4cb8-b61a-304f252e45ec", "${imageDeployerRoleGuid}", "${functionCodeDeployerRoleGuid}", BlobDataReader]);

        // Blob Data Reader is assigned to the rollout identity only in the new module (container scope); main.bicep passes the rollout identity to modules only.
        var assigners = RepositoryFiles.Files("infra", "*.bicep")
            .Where(f => !f.EndsWith("pipeline-access.bicep", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains($"blobDataReaderRoleId = '{BlobDataReader}'", StringComparison.Ordinal) && File.ReadAllText(f).Contains("principalResourceId", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();
        assigners.ShouldBe(["functionCodeDeployerAssignments.bicep"]);
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-6/S3")]
    public void ChangeRequestMarker_IsTheCurrentChangeRequest()
    {
        RepositoryFiles.Read("infra/change-request.txt").Trim().ShouldBe("INFRA-018");
    }
}
