using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.Main;

// FEAT-011: the words for the refusals of the contact request endpoints. Like the rest of the mapper: only the status, the stable code
// and the field codes are read, never a body text of Main, so none of Main's text can reach a page.
internal static partial class MainProblemMapper
{
    /// <summary>The field name of the consent checkbox in <see cref="ListingFormErrors"/> of the contact form.</summary>
    /// <summary>The stable code of Main's 403 for a caller whose e-mail address is not verified (FEAT-013).</summary>
    public const string EmailNotVerifiedCode = "email-not-verified";

    public const string ContactConsentField = "consent";

    /// <summary>The field name of the attached listings in <see cref="ListingFormErrors"/> of the contact form.</summary>
    public const string ContactAttachmentsField = "attachments";

    /// <summary>
    /// Maps a refused or failed send. A 400 is worded per code (consent, attachments) and shown next to the field; every other refusal
    /// is one sentence above the form. A 401 and a 403 are handled by the navigation before this is asked. <paramref name="dailyLimit"/> is the
    /// number of the eligibility answer, for the daily-limit sentence (the 429 itself does not carry it).
    /// </summary>
    public static ListingFormErrors MapContactCreate(MainFailure failure, int? dailyLimit = null, string? listingType = null)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.IsUnavailable || failure.IsAuthOutage)
        {
            return ListingFormErrors.OfSummary(ContactTexts.ContactUnavailable);
        }

        return failure.StatusCode switch
        {
            403 when failure.Code == EmailNotVerifiedCode => ListingFormErrors.OfSummary(ContactTexts.NoticeVerifyEmail),
            400 => MapContactBadRequest(failure, listingType),
            409 => ListingFormErrors.OfSummary(failure.Code switch
            {
                "listing-not-contactable" => ContactTexts.NoLongerAccepting,
                "own-listing" => ContactTexts.OwnListing,
                "attachment-not-eligible" => ContactTexts.AttachmentNotEligible,
                "contact-request-open" => ContactTexts.RequestOpen,
                "contact-cooldown" => ContactTexts.CoolDownUntil(failure.AvailableAgainAt),
                "contact-already-shared" => ContactTexts.AlreadyShared,
                "try-again" => UiText.TryAgainInAMoment,
                _ => UiText.ReloadAndTryAgain,
            }),
            429 when failure.Code == "contact-daily-limit" => ListingFormErrors.OfSummary(ContactTexts.DailyLimit(dailyLimit, failure.AvailableAgainAt), retryAfter: failure.RetryAfter),
            429 => ListingFormErrors.OfSummary(
                failure.RetryAfter is { } wait ? UiText.ListingThrottled(Auth.RetryAfter.Describe(wait)) : UiText.TooManyRequestsWithoutWait,
                retryAfter: failure.RetryAfter),
            503 => ListingFormErrors.OfSummary(ContactTexts.ContactUnavailable),
            _ => ListingFormErrors.OfSummary(UiText.ReloadAndTryAgain),
        };
    }

    /// <summary>
    /// Maps a refused accept, decline or withdraw to one sentence of Web's own. A 401, a 403 and a 404 are handled by the page and the
    /// navigation before this is asked. A request that was answered already is not a refusal: Main answers 200 with <c>changed = false</c>.
    /// </summary>
    public static string MapContactAnswer(MainFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.IsUnavailable || failure.IsAuthOutage)
        {
            return ContactTexts.NoticeUnavailable;
        }

        return failure.StatusCode switch
        {
            403 when failure.Code == EmailNotVerifiedCode => ContactTexts.NoticeVerifyEmail,
            429 => failure.RetryAfter is { } wait ? UiText.ListingThrottled(Auth.RetryAfter.Describe(wait)) : ContactTexts.NoticeThrottled,
            503 => ContactTexts.NoticeUnavailable,
            _ => UiText.ReloadAndTryAgain,
        };
    }

    /// <summary>The notice name (see <see cref="ContactTexts.NoticeText"/>) for a failed answer.</summary>
    public static string ContactAnswerNotice(MainFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.StatusCode == 403 && failure.Code == EmailNotVerifiedCode && !failure.IsUnavailable)
        {
            return ContactTexts.VerifyEmailNotice;
        }

        return failure.StatusCode == 429 && !failure.IsUnavailable ? ContactTexts.ThrottledNotice : ContactTexts.UnavailableNotice;
    }

    private static ListingFormErrors MapContactBadRequest(MainFailure failure, string? listingType)
    {
        string? consent = null;
        string? attachments = null;
        var unknown = false;

        foreach (var codes in failure.FieldErrors.Values)
        {
            foreach (var code in codes)
            {
                switch (code)
                {
                    case "consent.required":
                        consent = ContactTexts.ConsentRequired(listingType);
                        break;
                    case "consentVersion.unknown":
                        consent = ContactTexts.ConsentChanged;
                        break;
                    case "attachments.required":
                        attachments = ContactTexts.ChooseAtLeastOne(listingType);
                        break;
                    case "attachments.too-many":
                        attachments = ContactTexts.TooManyAttached;
                        break;
                    case "attachments.duplicate":
                        attachments = ContactTexts.AttachDuplicate;
                        break;
                    default:
                        unknown = true;
                        break;
                }
            }
        }

        var fields = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (consent is not null)
        {
            fields[ContactConsentField] = [consent];
        }

        if (attachments is not null)
        {
            fields[ContactAttachmentsField] = [attachments];
        }

        return new ListingFormErrors(fields, fields.Count == 0 || unknown ? [UiText.BadRequest] : []);
    }
}
