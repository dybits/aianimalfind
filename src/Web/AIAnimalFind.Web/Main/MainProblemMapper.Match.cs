using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.Main;

/// <summary>What a refused match confirmation shows: the words, and the other person's open request when the refusal points at one.</summary>
/// <param name="Errors">The words (a summary line, or the consent field).</param>
/// <param name="ReceivedRequestId">Set for <c>match-request-received</c>: the page links to this request.</param>
internal sealed record MatchConfirmFailure(ListingFormErrors Errors, Guid? ReceivedRequestId = null);

// FEAT-029: the words for the refusals of the match confirmation and of a dismissal of a confirmed pair. Like the rest of the mapper: only the status, the stable
// code and the field codes are read, never a body text of Main.
internal static partial class MainProblemMapper
{
    /// <summary>
    /// Maps a refused or failed confirmation. A 400 is worded per code and shown next to the consent; every other refusal is one sentence. A 401 is handled by the
    /// navigation before this is asked. <paramref name="counterpartType"/> is the type of the matched listing (it names "the finder" or "the owner").
    /// </summary>
    public static MatchConfirmFailure MapMatchConfirm(MainFailure failure, string? counterpartType = null)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.IsUnavailable || failure.IsAuthOutage)
        {
            return new MatchConfirmFailure(ListingFormErrors.OfSummary(ContactTexts.ContactUnavailable));
        }

        switch (failure.StatusCode)
        {
            case 400:
                return new MatchConfirmFailure(MapMatchConfirmBadRequest(failure, counterpartType));
            case 403 when failure.Code == EmailNotVerifiedCode:
                return new MatchConfirmFailure(ListingFormErrors.OfSummary(ContactTexts.NoticeVerifyEmail));
            case 404:
                return new MatchConfirmFailure(ListingFormErrors.OfSummary(MatchConfirmTexts.NoLongerAvailable));
            case 409 when failure.Code == "match-request-received":
                return new MatchConfirmFailure(ListingFormErrors.OfSummary(MatchConfirmTexts.RequestReceivedMessage), failure.RequestId);
            case 409:
                return new MatchConfirmFailure(ListingFormErrors.OfSummary(failure.Code switch
                {
                    "listing-not-contactable" or "listing-not-active" => ContactTexts.NoLongerAccepting,
                    "match-dismissed" => MatchConfirmTexts.DismissedFirst,
                    "contact-request-open" => MatchConfirmTexts.PendingRequestOpen,
                    "contact-cooldown" => MatchConfirmTexts.TryAgainAfter(failure.AvailableAgainAt),
                    "contact-already-shared" => ContactTexts.AlreadyShared,
                    "try-again" => UiText.TryAgainInAMoment,
                    _ => UiText.ReloadAndTryAgain,
                }));
            case 429 when failure.Code == "contact-daily-limit":
                return new MatchConfirmFailure(ListingFormErrors.OfSummary(ContactTexts.DailyLimit(null, failure.AvailableAgainAt), retryAfter: failure.RetryAfter));
            case 429:
                return new MatchConfirmFailure(ListingFormErrors.OfSummary(
                    failure.RetryAfter is { } wait ? UiText.ListingThrottled(Auth.RetryAfter.Describe(wait)) : UiText.TooManyRequestsWithoutWait,
                    retryAfter: failure.RetryAfter));
            case 503:
                return new MatchConfirmFailure(ListingFormErrors.OfSummary(ContactTexts.ContactUnavailable));
            default:
                return new MatchConfirmFailure(ListingFormErrors.OfSummary(UiText.ReloadAndTryAgain));
        }
    }

    /// <summary>The sentence for a refused "Not the same animal": a confirmed pair cannot be hidden; everything else is the general one.</summary>
    public static string MapDismiss(MainFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        return failure is { StatusCode: 409, Code: "match-confirmed", Reason: null } ? MatchConfirmTexts.ConfirmedCannotHide : UiText.MatchActionFailed;
    }

    private static ListingFormErrors MapMatchConfirmBadRequest(MainFailure failure, string? counterpartType)
    {
        string? consent = null;
        var unknown = false;

        foreach (var code in failure.FieldErrors.Values.SelectMany(codes => codes))
        {
            switch (code)
            {
                case "consent.required":
                    consent = MatchConfirmTexts.ConsentRequired(counterpartType);
                    break;
                case "consentVersion.unknown":
                    consent = MatchConfirmTexts.ConsentChanged;
                    break;
                default:
                    unknown = true;
                    break;
            }
        }

        var fields = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (consent is not null)
        {
            fields[MatchConfirmTexts.ConsentField] = [consent];
        }

        return new ListingFormErrors(fields, fields.Count == 0 || unknown ? [UiText.BadRequest] : []);
    }
}
