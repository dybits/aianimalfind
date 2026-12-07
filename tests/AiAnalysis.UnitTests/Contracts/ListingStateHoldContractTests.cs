using System.Reflection;
using System.Text.Json;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.UnitTests.Contracts;

/// <summary>FEAT-017 T1: the additive <c>analysisHold</c> member and the closed code lists.</summary>
public sealed class ListingStateHoldContractTests
{
    private static ListingStateV1 State(bool? hold) => new()
    {
        SchemaVersion = 1,
        ListingId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Version = 7,
        ChangedAt = new DateTimeOffset(2026, 11, 17, 10, 0, 0, TimeSpan.Zero),
        Status = "Active",
        AnalysisHold = hold,
    };

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void AnalysisHold_Null_IsAbsentFromJson()
    {
        var json = JsonSerializer.Serialize(State(null), AiContractJson.Options);

        json.ShouldNotContain("analysisHold");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void AnalysisHold_True_RoundTrips()
    {
        var json = JsonSerializer.Serialize(State(true), AiContractJson.Options);
        var back = JsonSerializer.Deserialize<ListingStateV1>(json, AiContractJson.Options);

        json.ShouldContain("\"analysisHold\":true");
        back!.AnalysisHold.ShouldBe(true);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void OldReader_IgnoresAnalysisHold()
    {
        var json = JsonSerializer.Serialize(State(true), AiContractJson.Options);

        var old = JsonSerializer.Deserialize<PreFeature017State>(json, AiContractJson.Options);

        old.ShouldNotBeNull();
        old.Version.ShouldBe(7);
        old.Status.ShouldBe("Active");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S2")]
    public void ListingState_NeverCarriesChipOrCounterpart()
    {
        var names = typeof(ListingStateV1).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name);

        names.ShouldNotContain(n => n.Contains("chip", StringComparison.OrdinalIgnoreCase)
            || n.Contains("counterpart", StringComparison.OrdinalIgnoreCase)
            || n.Contains("reason", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S5")]
    public void MatchReasonCodes_AreTheEightFixedValues()
    {
        MatchReasonCodes.All.ShouldBe(["SameMicrochip", "SameSpecies", "SimilarAppearance", "VerySimilarAppearance", "Nearby", "CloseInTime", "DifferentColour", "DifferentSize"]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S5")]
    public void MatchDistanceBands_AreTheFourFixedValues()
    {
        MatchDistanceBands.All.ShouldBe(["Under1Km", "From1To5Km", "From5To20Km", "Over20Km"]);
    }

    /// <summary>A copy of the reader shape before FEAT-017 (no hold member).</summary>
    private sealed record PreFeature017State(int SchemaVersion, Guid ListingId, long Version, DateTimeOffset ChangedAt, string Status);
}
