using System.Text.Json;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.UnitTests.Contracts;

/// <summary>FEAT-032 contract additions: two reason codes and the optional <c>recomputed</c> flag.</summary>
public sealed class MatchContractFeat032Tests
{
    [Fact]
    [Trait("AC", "FEAT-032/US-2")]
    public void All_ContainsTheTwoConflictCodes()
    {
        MatchReasonCodes.All.ShouldContain("DifferentColour");
        MatchReasonCodes.All.ShouldContain("DifferentSize");
        MatchReasonCodes.All.Distinct().Count().ShouldBe(MatchReasonCodes.All.Count);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3")]
    public void Recomputed_AbsentInJson_ReadsAsFalse_AndFalseIsNotWritten()
    {
        const string json = "{\"schemaVersion\":1,\"listingId\":\"11111111-2222-3333-4444-555555555555\",\"sourceVersion\":1,\"computedAt\":\"2026-10-14T12:00:05+00:00\",\"analysisState\":\"Analysed\",\"matches\":[]}";

        var document = JsonSerializer.Deserialize<ListingMatchesV1>(json, AiContractJson.Options)!;

        document.Recomputed.ShouldBeFalse();
        JsonSerializer.Serialize(document, AiContractJson.Options).ShouldNotContain("recomputed");
        JsonSerializer.Serialize(document with { Recomputed = true }, AiContractJson.Options).ShouldContain("\"recomputed\":true");
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3")]
    public void Scoring_IsOmittedWhenAbsent_AndRoundTripsWhenSet()
    {
        const string json = "{\"schemaVersion\":1,\"listingId\":\"11111111-2222-3333-4444-555555555555\",\"sourceVersion\":1,\"computedAt\":\"2026-10-14T12:00:05+00:00\",\"analysisState\":\"Analysed\",\"matches\":[]}";
        var document = JsonSerializer.Deserialize<ListingMatchesV1>(json, AiContractJson.Options)!;

        document.Scoring.ShouldBeNull();
        JsonSerializer.Serialize(document, AiContractJson.Options).ShouldNotContain("scoring");
        JsonSerializer.Deserialize<ListingMatchesV1>(JsonSerializer.Serialize(document with { Scoring = "0123456789abcdef" }, AiContractJson.Options), AiContractJson.Options)!.Scoring.ShouldBe("0123456789abcdef");
    }
}
