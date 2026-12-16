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
/// <param name="Reasons">Reason codes: SameMicrochip, SameSpecies, SimilarAppearance, VerySimilarAppearance, Nearby, CloseInTime, DifferentColour, DifferentSize (the AI is confident the colour or the size clearly differs; the score is lowered and the similar-appearance codes are absent). Clients ignore codes they do not know.</param>
/// <param name="Contact">What the author can do about this match (only in the author's matches list): confirm it, wait for the answer, the e-mail addresses were exchanged ... Absent on the redirect page and in the staff view.</param>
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
    IReadOnlyList<string> Reasons,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MatchContactResponse? Contact = null)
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
            view.Reasons,
            view.Contact is null ? null : MatchContactResponse.From(view.Contact));
    }
}

/// <summary>The contact state of a match card (FEAT-029): what the author's confirm control shows. It is the same rule the confirm endpoint applies, so the control and the refusal agree.</summary>
/// <param name="State">Available (the confirm control is shown), Waiting (a request about this listing is open), CoolDown (an earlier request ended without acceptance less than 24 hours ago), Exchanged (the e-mail addresses were exchanged) or Received (the other person already marked the pair as a match and their request is open).</param>
/// <param name="ConfirmedAt">When the author first confirmed this pair; absent when they never did.</param>
/// <param name="AvailableAgainAt">For CoolDown: when a new request may be sent.</param>
/// <param name="ReceivedRequestId">For Received: the open request of the other person, to answer in "My contact requests".</param>
internal sealed record MatchContactResponse(
    MatchContactState State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ConfirmedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? AvailableAgainAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ReceivedRequestId)
{
    public static MatchContactResponse From(MatchContactView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        return new MatchContactResponse(view.State, view.ConfirmedAt, view.AvailableAgainAt, view.ReceivedRequestId);
    }
}

/// <summary>The body of <c>POST /api/listings/{id}/matches/{counterpartId}/confirmation</c>.</summary>
/// <param name="Consent">Must be <c>true</c>: you agree to share your e-mail address if the other author accepts.</param>
/// <param name="ConsentVersion">The version of the match consent text you saw; 1 today.</param>
internal sealed record ConfirmMatchBody(bool Consent, int ConsentVersion);

/// <summary>The answer of a match confirmation.</summary>
/// <param name="Status">Sent (a request was sent, 201) or AlreadyConfirmed (you confirmed this pair before and the request is still open or was accepted; nothing was sent, 200).</param>
/// <param name="RequestId">The request that was sent, or the open or accepted one a repeat points at; absent when there is none to name.</param>
/// <param name="ConfirmedAt">When you first confirmed this pair.</param>
/// <param name="ExpiresAt">When the sent request expires (the other author has 7 days); absent for AlreadyConfirmed.</param>
internal sealed record MatchConfirmationResponse(
    MatchConfirmationStatus Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? RequestId,
    DateTimeOffset ConfirmedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ExpiresAt)
{
    public static MatchConfirmationResponse From(MatchConfirmationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return new MatchConfirmationResponse(result.Status, result.RequestId, result.ConfirmedAt, result.ExpiresAt);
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
/// <param name="AnalysisState">Pending, Analysing, Analysed, Unusable, Failed, Disabled, NotStartedChipMatch (a chip match is live, so the AI analysis has not started), NoPhoto (the listing has no photo, so there is nothing to analyse; no AI suggestions are returned, chip matches still are) or Unavailable (the AI result could not be read; the chip entries are still returned).</param>
/// <param name="Notice">Absent, or DifferentAnimalPhoto.</param>
/// <param name="ChipItems">At most five chip matches.</param>
/// <param name="MoreChipMatches">How many more chip matches exist.</param>
/// <param name="Items">The AI suggestions that are shown, best first (the tiers asked for, at most 50).</param>
/// <param name="ShownTier">The highest tier included in the items: 0 is the strongest group (30 % and more by default); a higher tier adds the next weaker group. Staff always get the last tier.</param>
/// <param name="HiddenCount">How many suggestions of 5 % or more are in a weaker tier than shown (0 for staff).</param>
/// <param name="NextTier">The next tier that has a hidden suggestion (an empty tier is skipped); absent when nothing is hidden.</param>
/// <param name="DismissedItems">The counterparts the author removed with "Not the same animal" that are still Active and would still be a match (a dismissal whose pair is no longer a match is left out): same card shape, never a <c>contact</c> member, chip matches first, then best score, at most 50 in total. Always present (maybe empty) in the author's answer; absent in the staff view.</param>
internal sealed record ListingMatchesResponse(
    string AnalysisState,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Notice,
    IReadOnlyList<MatchCardResponse> ChipItems,
    int MoreChipMatches,
    IReadOnlyList<MatchCardResponse> Items,
    int ShownTier,
    int HiddenCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? NextTier,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<MatchCardResponse>? DismissedItems = null)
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
            view.NextTier,
            view.DismissedItems is null ? null : [.. view.DismissedItems.Select(MatchCardResponse.From)]);
    }
}
