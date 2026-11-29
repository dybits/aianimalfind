using System.Text.Json.Serialization;
using Main.Application.Listings.Matches;
using Main.Domain.Listings;

namespace Main.Api.Features.Matches;

/// <summary>
/// One suggested counterpart. Public fields only: never the chip number (also not masked), the exact point, the counterpart's author id, an e-mail, a phone
/// number, traits, model text or raw score components. The counterpart's own public page applies its existing contact rules.
/// </summary>
/// <param name="ListingId">The counterpart listing.</param>
/// <param name="Kind">Chip (same microchip, decided live) or Vector (a look-alike suggested by the AI service).</param>
/// <param name="Title">The counterpart's generated title.</param>
/// <param name="Type">Lost or Found.</param>
/// <param name="Species">Dog, Cat, Bird or Other.</param>
/// <param name="OccurredOn">The day the counterpart was lost or found.</param>
/// <param name="AreaText">The counterpart's free-text area.</param>
/// <param name="ThumbnailPhotoId">The counterpart's first photo (fetch it with the photo endpoint); absent when it has none.</param>
/// <param name="ScorePercent">0 to 100; a chip match is 100.</param>
/// <param name="DistanceBand">Under1Km, From1To5Km, From5To20Km or Over20Km (from the two public points).</param>
/// <param name="DaysApart">The difference of the two dates in days (0 or more).</param>
/// <param name="Reasons">Reason codes: SameMicrochip, SameSpecies, SimilarAppearance, VerySimilarAppearance, Nearby, CloseInTime. Clients ignore codes they do not know.</param>
internal sealed record MatchCardResponse(
    Guid ListingId,
    MatchKind Kind,
    string Title,
    ListingType Type,
    Species Species,
    DateOnly OccurredOn,
    string AreaText,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ThumbnailPhotoId,
    int ScorePercent,
    string DistanceBand,
    int DaysApart,
    IReadOnlyList<string> Reasons)
{
    public static MatchCardResponse From(MatchCardView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        return new MatchCardResponse(
            view.ListingId,
            view.Kind,
            view.Title,
            view.Type,
            view.Species,
            view.OccurredOn,
            view.AreaText,
            view.ThumbnailPhotoId,
            view.ScorePercent,
            view.DistanceBand,
            view.DaysApart,
            view.Reasons);
    }
}

/// <summary>The chip matches of a listing for the redirect page.</summary>
/// <param name="Items">At most five, newest counterpart first.</param>
/// <param name="MoreCount">How many more chip matches exist.</param>
internal sealed record ChipMatchesResponse(IReadOnlyList<MatchCardResponse> Items, int MoreCount)
{
    public static ChipMatchesResponse From(ChipMatchesView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        return new ChipMatchesResponse([.. view.Items.Select(MatchCardResponse.From)], view.MoreCount);
    }
}

/// <summary>The matches of a listing: chip entries first, the analysis state, then the AI suggestions.</summary>
/// <param name="AnalysisState">Pending, Analysing, Analysed, Unusable, Failed, Disabled, NotStartedChipMatch (a chip match is live, so the AI analysis has not started) or Unavailable (the AI result could not be read; the chip entries are still returned).</param>
/// <param name="Notice">Absent, or DifferentAnimalPhoto.</param>
/// <param name="ChipItems">At most five chip matches.</param>
/// <param name="MoreChipMatches">How many more chip matches exist.</param>
/// <param name="Items">The AI suggestions that are shown, best first (the tiers asked for, at most 50).</param>
/// <param name="ShownTier">The highest tier included in the items: 0 is the strongest group (30 % and more by default); a higher tier adds the next weaker group. Staff always get the last tier.</param>
/// <param name="HiddenCount">How many suggestions of 5 % or more are in a weaker tier than shown (0 for staff).</param>
/// <param name="NextTier">The next tier that has a hidden suggestion (an empty tier is skipped); absent when nothing is hidden.</param>
internal sealed record ListingMatchesResponse(
    string AnalysisState,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Notice,
    IReadOnlyList<MatchCardResponse> ChipItems,
    int MoreChipMatches,
    IReadOnlyList<MatchCardResponse> Items,
    int ShownTier,
    int HiddenCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? NextTier)
{
    public static ListingMatchesResponse From(ListingMatchesView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        return new ListingMatchesResponse(
            view.AnalysisState,
            view.Notice,
            [.. view.ChipItems.Select(MatchCardResponse.From)],
            view.MoreChipMatches,
            [.. view.Items.Select(MatchCardResponse.From)],
            view.ShownTier,
            view.HiddenCount,
            view.NextTier);
    }
}
