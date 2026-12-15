using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>
/// FEAT-026 / INFRA-018 (ADR-0038): the AiAnalysis Function MI may delete, but never write, blobs in listing-state.
/// Text pins on the Bicep only: nothing is deployed, no Azure.
/// </summary>
public sealed class ListingStateDeleteRoleTests
{
    private const string BlobDataContributor = "ba92f5b4-2d11-453d-a403-e96b0029c9fe";
    private const string BlobDataReader = "2a2b9908-6ea1-4ae2-8e65-a410df84e7d1";
    private const string BlobActions = "Microsoft.Storage/storageAccounts/blobServices/containers/blobs/";

    private static string Module => RepositoryFiles.Read("infra/modules/aiDocumentStorage.bicep");

    private static string Block(string resourceName) =>
        Regex.Match(Module, $@"resource {resourceName} '[^']+' = \{{.*?\n\}}", RegexOptions.Singleline).Value;

    private static string Condition =>
        Regex.Match(Module, @"var listingStateDeleteOnlyCondition = '(.*)'\n", RegexOptions.None).Groups[1].Value.Replace("\\'", "'");

    [Fact]
    [Trait("AC", "FEAT-026/INFRA-018")]
    public void DeleterAssignment_IsBlobDataContributor_OnListingStateOnly_ForTheFunctionIdentity_WithAConditionV2()
    {
        var block = Block("fnListingStateDeleter");

        block.ShouldNotBeEmpty();
        Module.ShouldContain($"var blobDataContributorRoleId = '{BlobDataContributor}'");
        block.ShouldContain("name: guid(listingState.id, functionResourceId, blobDataContributorRoleId)");
        block.ShouldContain("scope: listingState");
        block.ShouldContain("roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRoleId)");
        block.ShouldContain("principalId: functionPrincipalId");
        block.ShouldContain("principalType: 'ServicePrincipal'");
        block.ShouldContain("condition: listingStateDeleteOnlyCondition");
        block.ShouldContain("conditionVersion: '2.0'");
    }

    [Fact]
    [Trait("AC", "FEAT-026/INFRA-018")]
    public void Condition_DeniesEveryBlobWriteAction_AndNeverRestrictsReadOrDelete()
    {
        var condition = Condition;

        condition.ShouldNotBeEmpty();
        foreach (var action in new[] { "write", "add/action", "move/action" })
        {
            condition.ShouldContain($"!(ActionMatches{{'{BlobActions}{action}'}})");
        }

        condition.ShouldNotContain($"{BlobActions}delete");
        condition.ShouldNotContain($"{BlobActions}read");

        // the OR branch is always false at the listing-state scope, so the denied actions are never allowed
        condition.ShouldContain("OR (@Resource[Microsoft.Storage/storageAccounts/blobServices/containers:name] StringNotEquals '${listingStateContainerName}')");
        Regex.Count(condition, @"\bOR\b").ShouldBe(1);
        Regex.Count(condition, @"\bAND\b").ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-026/INFRA-018")]
    public void ReaderAssignment_StaysUnchanged_SoTheTriggerKeepsReadingDuringRolloutAndRollback()
    {
        var reader = Block("fnListingStateReader");

        reader.ShouldContain("name: guid(listingState.id, functionResourceId, blobDataReaderRoleId)");
        reader.ShouldContain("scope: listingState");
        Module.ShouldContain($"var blobDataReaderRoleId = '{BlobDataReader}'");
    }

    [Fact]
    [Trait("AC", "FEAT-026/INFRA-018")]
    public void FunctionIdentity_HasNoUnconditionedContributorOnListingState()
    {
        var unconditioned = Regex.Matches(Module, @"resource \w+ '[^']+' = \{.*?\n\}", RegexOptions.Singleline)
            .Select(m => m.Value)
            .Where(b => b.Contains("scope: listingState") && b.Contains("principalId: functionPrincipalId") && b.Contains("blobDataContributorRoleId"))
            .Where(b => !b.Contains("condition: listingStateDeleteOnlyCondition"))
            .ToList();

        unconditioned.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-026/INFRA-018")]
    public void ChangeRequestMarker_IsTheCurrentChangeRequest()
    {
        RepositoryFiles.Read("infra/change-request.txt").Trim().ShouldBe("INFRA-021");
    }
}
