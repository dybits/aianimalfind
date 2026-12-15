using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>
/// FEAT-024 / INFRA-017: the migrator identity, its read-only SQL Status Reader role and the two T-SQL scripts (text pins, no Azure, no database).
/// </summary>
public sealed class MigratorInfraTests
{
    private static string Access => RepositoryFiles.Read("infra/pipeline-access.bicep");

    private static string AddScript => RepositoryFiles.Read("db/security/add-migrator.sql");

    private static string VerifyScript => RepositoryFiles.Read("db/security/verify-migrator.sql");

    private static string WithoutSqlComments(string sql) =>
        string.Join('\n', sql.Split('\n').Where(l => !l.TrimStart().StartsWith("--", StringComparison.Ordinal)));

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S3")]
    public void SqlStatusReaderRole_HasExactlyTwoReadActions_AndNothingElse()
    {
        var block = Regex.Match(Access, @"resource sqlStatusReaderRole '[^']+' = \{.*?\n\}", RegexOptions.Singleline).Value;
        block.ShouldNotBeEmpty();

        var actions = Regex.Match(block, @"actions: \[(.*?)\]", RegexOptions.Singleline).Groups[1].Value;
        Regex.Matches(actions, @"'([^']+)'").Select(m => m.Groups[1].Value).ToList()
            .ShouldBe(["Microsoft.Sql/servers/read", "Microsoft.Sql/servers/databases/read"]);
        block.ShouldContain("notActions: []");
        block.ShouldContain("dataActions: []");
        block.ShouldContain("notDataActions: []");
        block.ShouldContain("type: 'CustomRole'");
        Regex.Match(block, @"assignableScopes: \[(.*?)\]", RegexOptions.Singleline).Groups[1].Value.Trim().ShouldBe("resourceGroupScope");
        block.ShouldNotContain("*");
        foreach (var forbidden in new[] { "write", "delete", "listKeys", "Microsoft.Authorization" })
        {
            actions.ShouldNotContain(forbidden, Case.Insensitive);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S3")]
    public void SqlStatusReaderRole_IsAssignedToTheMigratorAtResourceGroupScope_NotSubscription()
    {
        Access.ShouldContain("var migrateIdentityName = 'id-aianimalfind-pipeline-migrate-${env}-${suffix}'");
        Access.ShouldContain("var sqlStatusReaderRoleName = 'AIAnimalFind SQL Status Reader'");
        Access.ShouldContain("var sqlStatusReaderRoleGuid = guid(subscription().id, resourceGroupName, sqlStatusReaderRoleName)");

        var assignment = Regex.Match(Access, @"module migrateSqlStatusReader '[^']+' = \{.*?\n\}", RegexOptions.Singleline).Value;
        assignment.ShouldContain("'modules/sqlStatusReaderAssignment.bicep'");
        assignment.ShouldContain("scope: resourceGroup(resourceGroupName)");
        assignment.ShouldContain("principalId: migrateIdentity.outputs.principalId");
        assignment.ShouldContain("roleDefinitionId: sqlStatusReaderRole.id");

        // never a subscription-scope assignment of the migrator
        // used only by the exclusion list and the resource-group module
        Regex.Count(Access, @"migrateIdentity\.outputs\.principalId").ShouldBe(2);
        var moduleText = RepositoryFiles.Read("infra/modules/sqlStatusReaderAssignment.bicep");
        moduleText.ShouldNotContain("targetScope = 'subscription'");
        moduleText.ShouldContain("Microsoft.Authorization/roleAssignments@");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S3")]
    public void MigratorIdentity_UsesTheSharedModule_WithAConditionalLockAndItsOwnCredentialName()
    {
        var module = Regex.Match(Access, @"module migrateIdentity '[^']+' = \{.*?\n\}", RegexOptions.Singleline).Value;

        module.ShouldContain("'modules/pipelineIdentity.bicep'");
        module.ShouldContain("identityName: migrateIdentityName");
        module.ShouldContain("federatedSubject: federatedSubjectMigrate");
        module.ShouldContain("federatedCredentialName: 'ado-sc-aianimalfind-dev-migrate'");
        module.ShouldContain("readOnlyLock: !empty(federatedSubjectMigrate)");
        Access.ShouldContain("param federatedSubjectMigrate string = ''");
        Access.ShouldContain("output migrateIdentityClientId string = migrateIdentity.outputs.clientId");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S3")]
    public void RbacCondition_NeverLetsAnApprovedApplyAssignTheStatusReaderRole_NorAnyRoleToTheMigrator()
    {
        var allowList = Regex.Match(Access, @"var allowedRoleIds = \[(.*?)\r?\n\]", RegexOptions.Singleline).Groups[1].Value;
        allowList.ShouldNotContain("sqlStatusReaderRoleGuid");
        Regex.Count(allowList, @"(?m)^\s+\S").ShouldBe(16);

        var rolloutList = Regex.Match(Access, @"var rolloutRoleList = .*").Value;
        rolloutList.ShouldNotContain("sqlStatusReader");

        Access.ShouldContain("${infraIdentity.outputs.principalId}, ${migrateIdentity.outputs.principalId}'");
        Access.ShouldContain("conditionVersion: '2.0'");

        // the status reader guid may appear only in its own definition and assignment, never in a condition
        var condition = Regex.Match(Access, @"var rbacCondition = .*").Value;
        condition.ShouldNotContain("sqlStatusReader");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S1")]
    public void ChangeRequestMarker_NamesInfra017_AndTheParameterFileHasAnEmptyDefaultForTheMigratorSubject()
    {
        RepositoryFiles.Read("infra/change-request.txt").Trim().ShouldBe("INFRA-021");
        RepositoryFiles.Read("infra/env/dev.pipeline-access.bicepparam")
            .ShouldContain("param federatedSubjectMigrate = readEnvironmentVariable('AAF_ADO_WIF_SUBJECT_MIGRATE', '')");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S1")]
    public void AddMigratorScript_GrantsTheThreeRoles_AndMaskingRightsOnlyInAuthAndMain()
    {
        var sql = WithoutSqlComments(AddScript);

        foreach (var role in new[] { "db_ddladmin", "db_datareader", "db_datawriter" })
        {
            sql.ShouldContain($"ALTER ROLE {role} ADD MEMBER [$(Identity)];");
        }

        sql.ShouldContain("CREATE USER [$(Identity)] FROM EXTERNAL PROVIDER;");
        sql.ShouldContain("IF DATABASE_PRINCIPAL_ID(N'$(Identity)') IS NULL");
        sql.ShouldContain("EngineEdition");
        sql.ShouldContain("IF N'$(Identity)' LIKE N'%]%'"); // nit: no bracket in the identity name

        // UNMASK / ALTER ANY MASK appear once each, both inside the auth/main branch
        var branch = Regex.Match(sql, @"IF DB_NAME\(\) IN \(N'auth', N'main'\)\s*BEGIN(.*?)END;", RegexOptions.Singleline).Groups[1].Value;
        branch.ShouldContain("GRANT UNMASK TO [$(Identity)];");
        branch.ShouldContain("GRANT ALTER ANY MASK TO [$(Identity)];");
        Regex.Count(sql, "UNMASK").ShouldBe(1);

        // SEC-024-01: db_ddladmin could plant a database-level DDL trigger; the denial is in every database, outside the auth/main branch
        sql.ShouldContain("DENY ALTER ANY DATABASE DDL TRIGGER TO [$(Identity)];", Case.Sensitive);
        branch.ShouldNotContain("DENY");
        Regex.Count(sql, "ALTER ANY MASK").ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S1")]
    public void AddMigratorScript_HasNoPassword_NoOwnerOrAdministrationRole_NoControl_AndNoBatchSeparator()
    {
        var sql = AddScript;

        foreach (var forbidden in new[] { "db_owner", "db_securityadmin", "db_accessadmin", "PASSWORD", "CONTROL", "WITH LOGIN", "CREATE LOGIN" })
        {
            sql.ShouldNotContain(forbidden, Case.Sensitive);
        }

        Regex.IsMatch(sql, @"\bsa\b", RegexOptions.IgnoreCase).ShouldBeFalse();
        Regex.IsMatch(sql, @"(?m)^\s*GO\s*$").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S1")]
    public void VerifyMigratorScript_ThrowsOnAdministrationRoles_Control_MaskingRules_MissingRoles_AndOtherIdentitiesInDdlAdmin()
    {
        var sql = WithoutSqlComments(VerifyScript);

        Regex.IsMatch(sql, @"r\.name IN \(N'db_owner', N'db_securityadmin', N'db_accessadmin'\)").ShouldBeTrue();
        sql.ShouldContain("THROW 50021");
        sql.ShouldContain("p.permission_name = N'CONTROL'");
        sql.ShouldContain("THROW 50022");
        sql.ShouldContain("THROW 50023"); // the three roles it needs
        sql.ShouldContain("IF DB_NAME() IN (N'auth', N'main') AND @maskCount <> 2");
        sql.ShouldContain("THROW 50024");
        sql.ShouldContain("IF DB_NAME() NOT IN (N'auth', N'main') AND @maskCount <> 0");
        sql.ShouldContain("THROW 50025");
        sql.ShouldContain("STRING_SPLIT(@others");
        sql.ShouldContain("r.name = N'db_ddladmin'");
        sql.ShouldContain("THROW 50026");
        sql.ShouldContain("FROM sys.triggers WHERE parent_class = 0"); // SEC-024-01
        sql.ShouldContain("THROW 50027");
        sql.ShouldContain("FROM sys.sql_modules WHERE execute_as_principal_id IS NOT NULL");
        sql.ShouldContain("THROW 50028");
        sql.ShouldContain("IF @others LIKE N'$(%' SET @others = N'';"); // the "Others" variable is optional
        VerifyScript.ShouldContain("pass Others=\"\" to skip");
        Regex.IsMatch(sql, @"(?m)^\s*GO\s*$").ShouldBeFalse();
        Regex.IsMatch(sql, @"(?m)^\s*(CREATE|ALTER|DROP|GRANT|REVOKE|INSERT|UPDATE|DELETE)\b").ShouldBeFalse("the verify script changes nothing");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S1")]
    public void DbReadme_ListsBothMigratorScripts()
    {
        var readme = RepositoryFiles.Read("db/README.md");

        readme.ShouldContain("security/add-migrator.sql");
        readme.ShouldContain("security/verify-migrator.sql");
        readme.ShouldContain("only after the identity's credential and lock exist"); // SEC-024-03
        RepositoryFiles.Read("README.md").ShouldContain("SQL Status Reader` (two read actions, resource-group scope) is kept on purpose"); // SEC-024-05
    }
}
