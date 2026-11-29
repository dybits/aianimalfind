using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>pipeline-access.bicep is human-applied: the pipeline never touches it, it holds no role-writing right and a constrained RBAC condition (text checks).</summary>
public sealed class PipelineAccessTests
{
    private static string Access => RepositoryFiles.Read("infra/pipeline-access.bicep");

    /// <summary>All Bicep files without comment lines (comments may mention what is forbidden).</summary>
    private static List<string> AllBicep() =>
        RepositoryFiles.Files("infra", "*.bicep")
            .Select(f => string.Join('\n', File.ReadAllLines(f).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal))))
            .ToList();

    private static List<string> ActionsOf(string bicep, string resourceSymbol)
    {
        var block = Regex.Match(bicep, @"resource " + resourceSymbol + @" '[^']+' = \{.*?\r?\n\}", RegexOptions.Singleline).Value;
        block.ShouldNotBeEmpty();
        var actions = Regex.Match(block, @"actions: \[(.*?)\]", RegexOptions.Singleline).Groups[1].Value;
        return Regex.Matches(actions, @"'([^']+)'").Select(m => m.Groups[1].Value).ToList();
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S1")]
    public void ImageDeployerRole_HasExactlyTheAllowListedActions_AndNoDataActionsOrDeletes()
    {
        var actions = ActionsOf(Access, "imageDeployerRole");

        actions.ShouldBe(
        [
            "Microsoft.App/containerApps/read",
            "Microsoft.App/containerApps/write",
            "Microsoft.App/containerApps/revisions/read",
            "Microsoft.App/containerApps/revisions/replicas/read",
            "Microsoft.App/managedEnvironments/read",
            "Microsoft.App/managedEnvironments/join/action",
        ]);
        var block = Regex.Match(Access, @"resource imageDeployerRole .*?\r?\n\}", RegexOptions.Singleline).Value;
        block.ShouldContain("dataActions: []");
        block.ShouldContain("resourceGroupScope");
        foreach (var forbidden in new[] { "delete", "listSecrets", "restart", "Microsoft.Authorization" })
        {
            actions.ShouldAllBe(a => !a.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S3")]
    public void AcsEmailSenderRole_KeepsTheThreeActionsOfTheMovedDefinition()
    {
        ActionsOf(Access, "acsEmailSenderRole").ShouldBe(
        [
            "Microsoft.Communication/CommunicationServices/Read",
            "Microsoft.Communication/CommunicationServices/Write",
            "Microsoft.Communication/EmailServices/write",
        ]);
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S3")]
    public void CustomRoleIds_UsesTheSameNamesAsTheDefinitions()
    {
        var ids = RepositoryFiles.Read("infra/modules/customRoleIds.bicep");

        foreach (var name in new[] { "AIAnimalFind Container App Image Deployer", "AIAnimalFind Deployment What-If", "AIAnimalFind ACS Email Sender", "AIAnimalFind Function Code Deployer" })
        {
            ids.ShouldContain($"'{name}'");
            Access.ShouldContain($"'{name}'");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S8")]
    public void PipelineAccess_IsNeverReferencedByThePipelineOrMainBicep_ExceptAsOfflineCompile()
    {
        var yaml = RepositoryFiles.Read("azure-pipelines.yml");
        var main = RepositoryFiles.Read("infra/main.bicep");

        main.ShouldNotContain("'pipeline-access");
        main.ShouldNotContain("'modules/pipeline-access");
        foreach (var line in yaml.Split('\n').Where(l => l.Contains("pipeline-access", StringComparison.Ordinal)))
        {
            var trimmed = line.TrimStart();
            (trimmed.StartsWith('#') || trimmed.Contains("az bicep build", StringComparison.Ordinal) || trimmed.Contains("bicepparam", StringComparison.Ordinal))
                .ShouldBeTrue($"pipeline-access may appear only in a comment or the offline compile: {trimmed}");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S3")]
    public void NoBicepFile_GrantsRoleDefinitionWriteRights()
    {
        foreach (var text in AllBicep())
        {
            text.ShouldNotContain("Role Definition Writer");
            Regex.IsMatch(text, @"^\s*'Microsoft\.Authorization/roleDefinitions/write'", RegexOptions.Multiline).ShouldBeFalse();
            text.ShouldNotContain("'Microsoft.Authorization/*'");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S3")]
    public void RbacCondition_AllowList_ContainsEveryRoleOfInfra_AndNeitherOwnerNorUserAccessAdminNorRbacAdmin()
    {
        var allowList = Regex.Match(Access, @"var allowedRoleIds = \[(.*?)\r?\n\]", RegexOptions.Singleline).Groups[1].Value;
        allowList.ShouldNotBeEmpty();
        var excluded = new[] { "f58310d9-a9f6-439a-9e8d-f62e7b41a168", "acdd72a7-3385-48ef-bd42-f606fba81ae7", "b24988ac-6180-42a0-ab88-20f7382dd24c" };

        var literals = AllBicep()
            .SelectMany(t => Regex.Matches(t, @"[A-Za-z]+RoleId = '([0-9a-f-]{36})'").Select(m => m.Groups[1].Value))
            .Where(g => !excluded.Contains(g))
            .Distinct()
            .ToList();
        literals.Count.ShouldBeGreaterThanOrEqualTo(12);
        foreach (var guid in literals)
        {
            allowList.ShouldContain(guid);
        }

        allowList.ShouldContain("imageDeployerRoleGuid");
        allowList.ShouldContain("whatIfRoleGuid");
        allowList.ShouldContain("acsEmailSenderRoleGuid");
        allowList.ShouldContain("functionCodeDeployerRoleGuid");
        Regex.Count(allowList, @"(?m)^\s+\S").ShouldBe(16); // 12 literal roles + 4 custom ids
        allowList.ShouldNotContain("8e3af657-a8ff-443c-a75c-2fe8c4bcb635"); // Owner
        allowList.ShouldNotContain("18d7d88d-d35e-4fb5-a5c3-7773c20a72d9"); // User Access Administrator
        allowList.ShouldNotContain("f58310d9-a9f6-439a-9e8d-f62e7b41a168"); // Role Based Access Control Administrator
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S3")]
    public void RbacCondition_ExcludesPlanInfraAndMigratorIdentities_AsAssignedPrincipalsOnWrite()
    {
        var condition = Regex.Match(Access, @"var rbacCondition = .*").Value;

        condition.ShouldContain("roleAssignments/write");
        condition.ShouldContain("roleAssignments/delete");
        condition.ShouldContain("RoleDefinitionId] ForAnyOfAnyValues:GuidEquals");
        condition.ShouldContain("PrincipalId] ForAnyOfAllValues:GuidNotEquals {${principalExclusion}}");
        Access.ShouldContain("var principalExclusion = '${planIdentity.outputs.principalId}, ${infraIdentity.outputs.principalId}, ${migrateIdentity.outputs.principalId}'");
        Access.ShouldContain("conditionVersion: '2.0'");
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-4/S3")]
    [Trait("AC", "FEAT-023/US-6/S1")]
    public void RbacCondition_LimitsTheRolloutIdentityToTheFourRolloutRoles()
    {
        var condition = Regex.Match(Access, @"var rbacCondition = .*").Value;

        // AcrPush + Image Deployer + Function Code Deployer + Storage Blob Data Reader (FEAT-023, ADR-0035)
        Access.ShouldContain("var rolloutRoleList = '8311e382-0749-4cb8-b61a-304f252e45ec, ${imageDeployerRoleGuid}, ${functionCodeDeployerRoleGuid}, 2a2b9908-6ea1-4ae2-8e65-a410df84e7d1'");
        condition.ShouldContain("PrincipalId] ForAnyOfAllValues:GuidNotEquals {${rolloutPrincipalId}} OR @Request[Microsoft.Authorization/roleAssignments:RoleDefinitionId] ForAnyOfAnyValues:GuidEquals {${rolloutRoleList}}");
        // the 16-GUID allow-list and the plan/infra exclusion stay
        condition.ShouldContain("GuidEquals {${allowedRoleList}} AND");
        condition.ShouldContain("GuidNotEquals {${principalExclusion}}");
        Regex.IsMatch(Access, @"@minLength\(36\)\s+param rolloutPrincipalId string").ShouldBeTrue();
        Regex.Count(Access, @"(?m)^\s+'[0-9a-f-]{36}' //").ShouldBe(12); // literal roles; plus the 4 custom ids = 16
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S8")]
    public void AllThreeIdentities_HaveAReadOnlyLock_AndSeparateCredentials()
    {
        Regex.Count(Access, @"readOnlyLock: true").ShouldBe(2);
        Access.ShouldContain("readOnlyLock: !empty(federatedSubjectMigrate)"); // FEAT-024: the migrator's lock exists only once its credential does
        var module = RepositoryFiles.Read("infra/modules/pipelineIdentity.bicep");
        module.ShouldContain("Microsoft.Authorization/locks@");
        module.ShouldContain("level: 'ReadOnly'");
        module.ShouldContain("param federatedCredentialName string = 'ado-sc-aianimalfind-dev'");
        Access.ShouldContain("federatedCredentialName: 'ado-sc-aianimalfind-dev-plan'");
        Access.ShouldContain("federatedCredentialName: 'ado-sc-aianimalfind-dev-infra'");
        Access.ShouldContain("federatedCredentialName: 'ado-sc-aianimalfind-dev-migrate'");
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S8")]
    public void PlanIdentity_HasOnlyReaderAndTheWhatIfRole()
    {
        ActionsOf(Access, "whatIfRole").ShouldBe(
        [
            "Microsoft.Resources/deployments/whatIf/action",
            "Microsoft.Resources/deployments/validate/action",
            "Microsoft.Resources/deployments/read",
        ]);
        Regex.Count(Access, @"principalId: planIdentity\.outputs\.principalId").ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-020/US-5/S8")]
    public void ParameterFile_ReadsExactlyTheFederationVariables_WithEmptyDefaults()
    {
        var text = RepositoryFiles.Read("infra/env/dev.pipeline-access.bicepparam");

        var names = Regex.Matches(text, @"readEnvironmentVariable\('(AAF_[A-Z_]+)'").Select(m => m.Groups[1].Value).ToList();
        names.ShouldBe(["AAF_OWNER", "AAF_ROLLOUT_PRINCIPAL_ID", "AAF_ADO_WIF_ISSUER", "AAF_ADO_WIF_SUBJECT_PLAN", "AAF_ADO_WIF_SUBJECT_INFRA", "AAF_ADO_WIF_SUBJECT_MIGRATE"]);
        text.ShouldContain("readEnvironmentVariable('AAF_ADO_WIF_SUBJECT_MIGRATE', '')");
    }
}
