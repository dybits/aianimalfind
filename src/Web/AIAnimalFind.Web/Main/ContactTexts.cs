using System.Globalization;

namespace AIAnimalFind.Web.Main;

/// <summary>
/// Every user-facing text of the contact request pages (FEAT-011) in one place, in Web's own words: nothing here comes from Main. The
/// wording of the quoted sentences is the one approved in the story (US-1, US-2); the rest is fixed text of the pages.
/// </summary>
internal static class ContactTexts
{
    /// <summary>The largest number of listings a request can carry (BR-14, <c>ContactRequests:MaxAttachments</c>).</summary>
    public const int MaxAttached = 3;

    /// <summary>
    /// The version of the consent text on the form (<c>ContactRequests:ConsentVersion</c>); Main refuses one it does not know. Version 1 means "my e-mail
    /// is shared with the other party only if they accept", in the three wordings (owner, finder, other person): the version names the meaning of the
    /// agreement, not the noun, so the wording by listing type does not change it (FEAT-014 architecture, section 1). Bump it only if the meaning changes.
    /// </summary>
    public const int ConsentVersion = 1;

    /// <summary>The largest daily limit Main accepts (<c>ContactRequests:DailyLimit</c> is 1 to 100); a larger number is not shown.</summary>
    public const int MaxDailyLimit = 100;

    /// <summary>The page size of the request lists (fixed by the contract).</summary>
    public const int PageSize = 20;

    /// <summary>
    /// Who the person is writing to, by the type of the listing: <c>owner</c> for a Lost listing, <c>finder</c> for a Found one (a sighting included),
    /// <c>other person</c> when the type is not known. "Author" stays in the staff screens only.
    /// </summary>
    public static string Role(string? listingType) => listingType switch
    {
        "Lost" => "owner",
        "Found" => "finder",
        _ => "other person",
    };

    private static string The(string? listingType) => "the " + Role(listingType);

    private static string TheCapital(string? listingType) => "The " + Role(listingType);

    private static bool IsKnown(string? listingType) => listingType is "Lost" or "Found";

    // The listing page.
    public static string ContactTheAuthor(string? listingType) => IsKnown(listingType) ? "Contact " + The(listingType) : "Send a contact request";

    public const string SignInFirstHint = "You will be asked to sign in first.";
    public static string ShareHint(string? listingType) => $"Your e-mail address is shared only if {The(listingType)} accepts.";
    public const string NoLongerAccepting = "This listing is no longer accepting contact.";
    public static string NoEligibleListing(string? listingType) =>
        IsKnown(listingType) ? $"To contact {The(listingType)}, first publish your own listing." : "To send a request, first publish your own listing.";
    public const string CreateAListing = "Create a listing";
    public const string AlreadyShared = "You already exchanged e-mails about this listing.";
    public const string ViewSentRequests = "View my sent requests";
    public const string ContactUnavailable = "Contact requests are temporarily unavailable. Please try again in a moment.";

    // The contact form.
    public static string FormHeading(string? listingType) => IsKnown(listingType) ? "Contact " + The(listingType) : "Contact request";
    public const string BackToListing = "Back to the listing";
    public static string AttachLegend(string? listingType) => $"Your listings to show {The(listingType)} (choose 1 to 3)";

    public static string AttachHint(string? listingType) =>
        $"{TheCapital(listingType)} sees which of your public listings you attach, so they know who is asking. No e-mail or phone number is shown.";

    public static string PrivacyNote(string? listingType) =>
        $"{TheCapital(listingType)} will see which of your public listings you attached. The listings are already public and show only their public fields: no exact location, no e-mail, no phone. Nothing else about you is shown before {The(listingType)} accepts.";

    public static string ConsentLabel(string? listingType) => $"I agree to share my e-mail address if {The(listingType)} accepts";

    public static string ConsentExplain(string? listingType) =>
        $"Your e-mail address is sent to {The(listingType)} only if they accept, and only in an e-mail. You get {The(listingType)}'s address in the same way. There is no free-text message.";
    public const string SendRequest = "Send request";
    public const string Cancel = "Cancel";
    public static string RequestSent(string? listingType) => $"Request sent. {TheCapital(listingType)} has 7 days to answer.";

    public static string ChooseAtLeastOne(string? listingType) => $"Choose at least one of your listings so {The(listingType)} knows who is asking.";
    public const string TooManyAttached = "You can attach up to 3 listings.";
    public const string AttachDuplicate = "Each listing can be attached only once.";
    public static string ConsentRequired(string? listingType) => $"Please agree to share your e-mail if {The(listingType)} accepts.";
    public const string ConsentChanged = "The agreement text has changed. Please reload the page and try again.";
    public const string AttachmentNotEligible = "One of the listings you chose cannot be attached any more. Please reload the page and choose again.";
    public const string OwnListing = "This is your own listing.";
    public const string RequestOpen = "You already sent a request for this listing.";

    // The lists and the details.
    public const string ListHeading = "Contact requests";
    public const string Received = "Received";
    public const string Sent = "Sent";
    public const string NoRequestsYet = "No contact requests yet.";
    public const string PreviousPage = "Previous page";
    public const string NextPage = "Next page";
    public const string NoLongerAvailable = "No longer available";
    public const string DetailHeading = "Contact request";
    public const string BackToRequests = "Back to contact requests";
    public const string ListingAsked = "Listing";
    public const string AttachedHeading = "The requester's listings";
    public const string NothingSharedUntilAccept = "No e-mail or phone is shared until you accept.";
    public static string RequesterWaiting(string? listingType) => $"{TheCapital(listingType)} has not answered yet. Your e-mail address is shared only if they accept.";
    /// <summary>The accessible name of an action link in the list: the visible words first, then the listing ("Decline: Lost dog - Kaunas").</summary>
    public static string ActionLabel(string visibleText, string? listingTitle) => $"{visibleText}: {listingTitle}";

    /// <summary>The waiting line when the match sentence above already says the address is shared only if they accept.</summary>
    public static string RequesterWaitingShort(string? listingType) => $"{TheCapital(listingType)} has not answered yet.";
    public const string AcceptButton = "Share my e-mail";
    public const string DeclineButton = "Decline";
    public const string WithdrawButton = "Cancel request";
    public const string KeepRequest = "Keep the request";
    public const string ConfirmAcceptHeading = "Share your e-mail address?";
    public const string ConfirmAcceptText = "You and the requester will each get an e-mail with the other person's address. This cannot be undone.";
    public const string ConfirmDeclineHeading = "Decline this request?";
    public const string ConfirmDeclineText = "Nothing is shared. The requester is only told that the request was not accepted, with no reason.";
    public const string ConfirmWithdrawHeading = "Cancel this request?";
    public static string ConfirmWithdrawText(string? listingType) =>
        $"Nothing is shared. {TheCapital(listingType)} is not told. You can send a new request for this listing after 24 hours.";
    public const string SpamHint = "If you do not see the e-mail, check your spam folder.";
    public const string DeliveryPending = "Your e-mail is on its way. It can take a few minutes.";
    public const string DeliverySent = "The e-mail was sent.";
    public const string DeliveryFailed = "We could not send the e-mail. Please try again later.";

    // Requests that came from a match confirmation (FEAT-029).
    public const string MatchLabel = "Match";
    // The "nothing is shared until you accept" note follows on the page (NothingSharedUntilAccept), so it is not repeated here.
    public const string MatchRequestAuthorText = "Someone marked your listing as a match.";
    public const string MatchRequestRequesterText = "You said this is a match. Your e-mail address is shared only if they accept.";

    // What a page says after an answer (the notice is one of the fixed names below, never free text).
    public const string NoticeAccepted = "You shared your e-mail address. The requester gets it by e-mail, and you get theirs.";
    public const string NoticeDeclined = "The request was declined. Nothing was shared.";
    public const string NoticeWithdrawn = "The request was cancelled.";
    public const string NoticeUnchanged = "This request had been answered already. Nothing was changed.";
    public const string NoticeThrottled = "Too many requests. Please wait a moment and try again.";
    public const string NoticeUnavailable = "This is temporarily unavailable. Please try again in a moment.";
    public const string NoticeVerifyEmail = "Verify your e-mail first";
    public const string VerifyEmailLinkText = "Verify your e-mail";
    public const string NoticeNoEmail = "We could not find the e-mail address of your account, so nothing was shared. Please sign out, sign in again and try once more.";

    // The contact form when the session carries no e-mail address (Main needs it to send and answers 401 without it).
    public const string NoAccountEmail = "We could not find the e-mail address of your account, so the request was not sent. Please sign out, sign in again and try once more.";

    // Notices by their name in the address of the details page.
    public const string SentNotice = "sent";
    public const string AcceptedNotice = "accepted";
    public const string DeclinedNotice = "declined";
    public const string WithdrawnNotice = "withdrawn";
    public const string UnchangedNotice = "unchanged";
    public const string ThrottledNotice = "throttled";
    public const string UnavailableNotice = "unavailable";
    public const string NoEmailNotice = "no-email";
    public const string VerifyEmailNotice = "verify-email";

    /// <summary>The words of a notice name, or <see langword="null"/> for a name Web did not write. <paramref name="listingType"/> words the "sent" notice.</summary>
    public static string? NoticeText(string? name, string? listingType = null) => name switch
    {
        SentNotice => RequestSent(listingType),
        AcceptedNotice => NoticeAccepted,
        DeclinedNotice => NoticeDeclined,
        WithdrawnNotice => NoticeWithdrawn,
        UnchangedNotice => NoticeUnchanged,
        ThrottledNotice => NoticeThrottled,
        UnavailableNotice => NoticeUnavailable,
        NoEmailNotice => NoticeNoEmail,
        VerifyEmailNotice => NoticeVerifyEmail,
        _ => null,
    };

    public static string RequestSentOn(DateTimeOffset sentAt) =>
        string.Create(CultureInfo.InvariantCulture, $"Request sent on {sentAt.UtcDateTime:d MMMM yyyy}.");

    public static string CoolDownUntil(DateTimeOffset? availableAgainAt) =>
        availableAgainAt is { } time
            ? $"You can send a new request for this listing after {Time(time)}."
            : "You can send a new request for this listing a little later.";

    /// <summary>
    /// "Daily limit reached (10). Try again after 29 October 2026, 14:30 UTC." (the story's sentence). The number is the one Main sends in the
    /// eligibility answer; without a usable one the sentence leaves it out rather than guess.
    /// </summary>
    public static string DailyLimit(int? limit, DateTimeOffset? availableAgainAt)
    {
        var reached = limit is > 0 and <= MaxDailyLimit
            ? string.Create(CultureInfo.InvariantCulture, $"Daily limit reached ({limit}).")
            : "Daily limit reached.";
        return availableAgainAt is { } time ? $"{reached} Try again after {Time(time)}." : $"{reached} Try again later.";
    }

    public static string AttachedCount(int count) => count == 1 ? "1 listing attached" : string.Create(CultureInfo.InvariantCulture, $"{count} listings attached");

    public static string Date(DateTimeOffset value) => value.UtcDateTime.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    public static string Deadline(DateTimeOffset value) => $"Answer by {Time(value)}";

    public static string ExpiresOn(DateTimeOffset value) => $"Expires on {Date(value)}";

    /// <summary>A time in words and in UTC (the pages know no time zone of the person).</summary>
    public static string Time(DateTimeOffset value) => value.UtcDateTime.ToString("d MMMM yyyy, HH:mm 'UTC'", CultureInfo.InvariantCulture);

    /// <summary>
    /// The status of a request in words, for the person who sees it. The requester only ever gets <c>Open</c>, <c>Accepted</c>,
    /// <c>Withdrawn</c> or <c>NotAccepted</c>: a stored <c>Declined</c>, <c>Expired</c> or <c>Cancelled</c> in a requester's view (which Main
    /// does not send) is worded as "Not accepted" all the same, so a declined and an unanswered request can never look different (A6).
    /// </summary>
    public static string StatusText(string? status, bool authorView) => (status, authorView) switch
    {
        ("Open", true) => "Waiting for your answer",
        ("Open", false) => "Open",
        ("Accepted", _) => "Accepted",
        ("Declined", true) => "Declined",
        ("Expired", true) => "Expired",
        ("Cancelled", true) => "Cancelled",
        ("Withdrawn", false) => "Withdrawn",
        ("NotAccepted" or "Declined" or "Expired" or "Cancelled", false) => "Not accepted",
        _ => "Status unavailable",
    };

    /// <summary>The line about the e-mail of an accepted request, or <see langword="null"/> when there is nothing to say.</summary>
    public static string? DeliveryText(string? status, string? delivery)
    {
        if (!string.Equals(status, "Accepted", StringComparison.Ordinal))
        {
            return null;
        }

        return delivery switch
        {
            "Pending" => DeliveryPending,
            "Sent" => DeliverySent,
            "Failed" => DeliveryFailed,
            _ => null,
        };
    }
}
