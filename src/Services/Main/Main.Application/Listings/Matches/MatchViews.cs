using Main.Domain.Listings;

namespace Main.Application.Listings.Matches;

/// <summary>Where a match entry comes from.</summary>
public enum MatchKind
{
    /// <summary>The same microchip number (decided live in Main).</summary>
    Chip,

    /// <summary>A look-alike found by the AI service.</summary>
    Vector,
}

/// <summary>The reason codes Main itself sets (the AI codes are validated by the result reader against the contract list).</summary>
public static class MatchReasons
{
    public const string SameMicrochip = "SameMicrochip";

    /// <summary>Every code of the contract (a test pins that this equals <c>MatchReasonCodes.All</c>). A code outside the list drops the entry.</summary>
    public static readonly IReadOnlyList<string> All = ["SameMicrochip", "SameSpecies", "SimilarAppearance", "VerySimilarAppearance", "Nearby", "CloseInTime", "DifferentColour", "DifferentSize"];
}

/// <summary>
/// One suggested counterpart as the author sees it. Public fields only: no chip number (also not masked), no exact point, no author id,
/// no contact data, no traits, no raw score components.
/// </summary>
/// <param name="ListingId">The counterpart listing.</param>
/// <param name="Kind">Chip or Vector.</param>
/// <param name="Title">The counterpart's generated title.</param>
/// <param name="Type">Lost or Found.</param>
/// <param name="Species">The species.</param>
/// <param name="OccurredOn">The day the counterpart was lost or found.</param>
/// <param name="AreaText">The counterpart's free-text area.</param>
/// <param name="ThumbnailPhotoId">The counterpart's first photo, when it has one.</param>
/// <param name="ScorePercent">0 to 100 (a chip match is 100).</param>
/// <param name="DistanceBand">One of the four bands, from the two public points.</param>
/// <param name="DaysApart">The absolute difference of the two dates in days.</param>
/// <param name="Reasons">Reason codes the UI turns into text.</param>
/// <param name="Contact">What the author can do about this match (confirm, wait, exchanged ...); <see langword="null"/> for the redirect page and the staff view, which offer no contact action.</param>
public sealed record MatchCardView(
    Guid ListingId,
    MatchKind Kind,
    string Title,
    ListingType Type,
    Species Species,
    DateOnly OccurredOn,
    string AreaText,
    Guid? ThumbnailPhotoId,
    int ScorePercent,
    string DistanceBand,
    int DaysApart,
    IReadOnlyList<string> Reasons,
    MatchContactView? Contact = null);

/// <summary>The contact state of a match card (FEAT-029): computed by <see cref="MatchContactRules"/>, the same rule the confirm endpoint applies.</summary>
/// <param name="State">The state of the pair for the author.</param>
/// <param name="ConfirmedAt">When the author first confirmed this pair, or <see langword="null"/>.</param>
/// <param name="AvailableAgainAt">For <see cref="MatchContactState.CoolDown"/>: when a new request may be sent.</param>
/// <param name="ReceivedRequestId">For <see cref="MatchContactState.Received"/>: the open request of the other person.</param>
public sealed record MatchContactView(MatchContactState State, DateTimeOffset? ConfirmedAt, DateTimeOffset? AvailableAgainAt, Guid? ReceivedRequestId);

/// <summary>The chip matches of a listing (redirect page).</summary>
/// <param name="Items">At most the configured number, newest first.</param>
/// <param name="MoreCount">How many more exist.</param>
public sealed record ChipMatchesView(IReadOnlyList<MatchCardView> Items, int MoreCount);

/// <summary>The matches of a listing: chip entries first, then the analysis state and the vector entries.</summary>
/// <param name="AnalysisState">One of <see cref="MatchAnalysisStates"/>.</param>
/// <param name="Notice">null or <c>DifferentAnimalPhoto</c> (from the result document).</param>
/// <param name="ChipItems">The chip matches.</param>
/// <param name="MoreChipMatches">How many more chip matches exist.</param>
/// <param name="Items">The shown vector matches, best first (by tier, FEAT-022).</param>
/// <param name="ShownTier">The highest tier included in <paramref name="Items"/>.</param>
/// <param name="HiddenCount">How many valid vector matches are hidden because of the tier.</param>
/// <param name="NextTier">The next tier that has a hidden match; null when none is hidden.</param>
/// <param name="DismissedItems">The matches the author removed that are still live and would still be a match (FEAT-035; no contact state, at most <c>MatchDisplay:MaxItems</c>, chip first, then best score); <see langword="null"/> for the staff view.</param>
public sealed record ListingMatchesView(
    string AnalysisState,
    string? Notice,
    IReadOnlyList<MatchCardView> ChipItems,
    int MoreChipMatches,
    IReadOnlyList<MatchCardView> Items,
    int ShownTier = 0,
    int HiddenCount = 0,
    int? NextTier = null,
    IReadOnlyList<MatchCardView>? DismissedItems = null);
