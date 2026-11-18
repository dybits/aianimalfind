namespace AIAnimalFind.Web.Auth;

/// <summary>
/// Every user-facing message of the sign-in flows in one place (the wording approved in the FEAT-004 story, US-1 to US-7).
/// Nothing here comes from Auth: Auth's texts, types and trace ids are never rendered (US-7).
/// </summary>
internal static class UiText
{
    // US-1 field messages (Web validates first, with the same rules as Auth).
    public const string EmailRequired = "Enter your email address.";
    public const string EmailInvalid = "Enter a valid email address.";
    public const string EmailTooLong = "Email must be at most 254 characters.";
    public const string PasswordRequired = "Enter your password.";
    public const string PasswordTooShort = "Password must be at least 10 characters.";
    public const string PasswordNeedsDigit = "Password needs at least one digit.";
    public const string PasswordNeedsLetter = "Password needs at least one letter.";
    public const string PasswordTooLong = "Password must be at most 128 characters.";
    public const string PasswordSameAsEmail = "Password must not be the same as your email.";

    /// <summary>Shown next to the password field of the registration form before anything is submitted.</summary>
    public const string PasswordRules = "10 to 128 characters, at least one letter and one digit, must not be the same as your email";

    /// <summary>Used when Auth rejects the password with a text Web does not know.</summary>
    public const string PasswordInvalid = "Enter a valid password.";

    // Error pages (US-7).
    public const string UnexpectedError = "Something went wrong. Please reload the page.";
    public const string PageNotFound = "Page not found";

    // Notices.
    public const string SessionEnded = "Your session has ended. Please sign in again.";
    public const string GoogleHint = "Signed up with Google? Use the Google button instead.";
    public const string CanRetryNow = "You can try again now.";
    public const string SignedOutLocally = "You were signed out on this device.";
    public const string ListingsComingSoon = "Listings are coming soon.";
    public const string AdminComingSoon = "User and role management is coming soon.";
    public const string AccessDenied = "Access denied";

    // US-3 Google sign-in.

    /// <summary>
    /// The static note under the Google button on /login and /register (Gate 2 Q1 a, 2026-10-12): Auth does not say whether a
    /// sign-in linked an existing account, so the person is told before the click. Wrong once a password can be kept next to
    /// Google (planned PR C): change this one constant and its test row.
    /// </summary>
    public const string GoogleLinkNote = "If you already have a password account with this Gmail address, signing in with Google links it and your password stops working.";

    public const string GoogleNotAvailable = "Google sign-in is not available right now.";
    public const string GoogleEmailNotVerified = "Google says your email address is not verified. Verify it with Google and try again.";
    public const string GoogleFailed = "Google sign-in failed. Please try again.";
    public const string GoogleConflict = "We could not sign you in with this Google account. Try again, or contact support if it keeps happening.";
    public const string GoogleUnavailable = "Google sign-in is temporarily unavailable. You can still sign in with your email and password.";

    // US-2 / US-7 summaries.
    public const string InvalidCredentials = "Invalid email or password.";
    public const string AccountExists = "An account with this email already exists.";
    public const string AccountCreatedPleaseSignIn = "Your account was created. Please sign in.";
    public const string BadRequest = "We could not read your request. Please try again.";
    public const string ReloadAndTryAgain = "Something went wrong. Please reload the page and try again.";
    public const string Unavailable = "Sign-in is temporarily unavailable. Please try again in a moment.";
    public const string ThrottledWithoutWait = "Too many attempts. Please wait a minute and try again.";

    /// <summary>Announced politely when the countdown after a 429 starts ("You can try again in 45 seconds.").</summary>
    public static string CanRetryIn(string wait) => $"You can try again in {wait}.";

    /// <summary>The 429 message of the registration form with the wait written out ("30 minutes").</summary>
    public static string SignUpThrottled(string wait) => $"Too many sign-up attempts. Try again in {wait}.";

    /// <summary>The 429 message of the sign-in forms with the wait written out ("45 seconds").</summary>
    public static string Throttled(string wait) => $"Too many attempts. Try again in {wait}.";

    // FEAT-005 PR 1: publishing and viewing listings (the wording of the story, US-1, US-3/S9, US-5, US-8).

    // Form fields.
    public const string TypeRequired = "Choose whether the pet was lost or found.";
    public const string SpeciesRequired = "Choose the species.";
    public const string DateRequired = "Enter the date.";
    public const string DateInvalid = "Enter a valid date.";
    public const string DateInFuture = "The date must not be in the future.";
    public const string DateTooOld = "The date must not be older than one year.";
    public const string AreaInvalid = "Enter the area, 3 to 100 characters.";
    public const string LatitudeInvalid = "Enter the latitude as a number from -90 to 90 with at most 6 decimals, or use your current location.";
    public const string LongitudeInvalid = "Enter the longitude as a number from -180 to 180 with at most 6 decimals, or use your current location.";
    public const string RadiusInvalid = "Enter a radius from 50 m to 10 000 m.";
    public const string AreaUnsafe = "Area contains characters that are not allowed.";
    public const string DescriptionUnsafe = "Description contains characters that are not allowed.";
    public const string BreedUnsafe = "Breed contains characters that are not allowed.";
    public const string ColourUnsafe = "Colour contains characters that are not allowed.";
    public const string PhoneUnsafe = "Phone number contains characters that are not allowed.";
    public const string DescriptionTooLong = "Description must be at most 2000 characters.";
    public const string BreedTooLong = "Breed must be at most 60 characters.";
    public const string ColourTooLong = "Colour must be at most 100 characters.";
    public const string ChipInvalid = "The chip number can have at most 23 letters and digits (spaces and dashes are ignored).";
    public const string ChipCharacters = "The chip number can contain only letters and digits.";
    public const string ChipHint = "Spaces and dashes are ignored.";
    public const string SizeInvalid = "Choose one of the listed sizes.";
    public const string CollarInvalid = "Choose one of the listed answers.";
    public const string SightingOnlyInvalid = "Only a found pet can be marked as only seen.";
    public const string FieldInvalid = "Check this value.";

    // Photos (US-1 outline and US-8/S2).
    public const string PhotoNeededForFound = "Add at least 1 photo of the animal";
    public const string PhotoTooLarge = "Each photo must be 5 MB or smaller";
    public const string PhotoOptimising = "Optimising photo {n} of {m}...";
    public const string PhotoOptimised = "Photo optimised for upload";
    public const string PhotoTooLargeAfterCompression = "This photo is too large even after compression. Choose a smaller one.";
    public const string PhotoUnsupportedType = "Only JPEG, PNG or WebP photos are allowed";
    public const string PhotoInvalid = "This file is not a valid image";
    public const string PhotosTooMany = "You can add up to 5 photos";
    public const string ReselectPhotos = "Please select your photos again";

    // Limits and outages (US-1/S7, US-8).
    public const string DailyListingLimit = "You have reached the daily limit of 5 new listings";
    public const string ActiveListingLimit = "You can have at most 20 active listings. Close one first.";
    public const string TryAgainInAMoment = "Your previous request is still being processed. Please try again in a moment.";
    public const string PublishingUnavailable = "Publishing is temporarily unavailable. Please try again in a moment.";
    public const string ListingsUnavailable = "Listings are temporarily unavailable. Please try again in a moment.";
    public const string UploadTooLarge = "The photos together are larger than 30 MB. Choose fewer or smaller photos.";
    public const string TooManyRequestsWithoutWait = "Too many requests. Please wait a moment and try again.";

    public const string CorrectMarkedFields = "Please correct the marked fields.";

    // Pages (US-1, US-3/S9, US-5).
    public const string ListingNoLongerActive = "This listing is no longer active";
    public const string NoPhoto = "No photo";
    public const string NoListingsYet = "You have no listings yet";
    public const string IWantToPostLost = "I lost a pet";
    public const string IWantToPostFound = "I found a pet";
    public const string MicrochippedPublic = "Microchipped";

    /// <summary>FEAT-016 US-3: the notice under the description field of the create and edit form. Pinned by a test; the privacy backlog entry uses the same wording.</summary>
    public const string AuthorTextAiNotice =
        "The text of this field (and breed, colour, size and collar) is sent to the AI model (Claude) for analysis to find matches. " +
        "Do not enter personal data: no phone number, e-mail, address or name. " +
        "E-mails, phone numbers and links are also removed automatically as a safety net.";

    // Browse and search (US-4).
    public const string BrowseTitle = "Browse listings";
    public const string NoSearchResults = "No listings match. Try a larger radius or fewer filters.";
    public const string ClearFilters = "Clear filters";
    public const string NoMoreResults = "No more results.";
    public const string SearchTypeInvalid = "Choose Lost or Found.";
    public const string SearchSpeciesInvalid = "Choose a species from the list.";
    public const string SearchSortInvalid = "Choose how to sort the listings.";
    public const string SearchSortNeedsOrigin = "Sorting by distance needs a search point. Enter a latitude, a longitude and a radius, or use your location.";
    public const string SearchDateInvalid = "Enter the date as year-month-day, for example 2026-10-14.";
    public const string SearchDateOrder = "The last date cannot be before the first date.";
    public const string SearchTextTooLong = "Use at most 100 characters.";
    public const string SearchTextTooManyWords = "Use at most 5 words.";
    public const string SearchOriginIncomplete = "Enter the latitude, the longitude and the radius together, or leave all three empty.";
    public const string SearchLatitudeInvalid = "Enter a latitude between -90 and 90.";
    public const string SearchLongitudeInvalid = "Enter a longitude between -180 and 180.";
    public const string SearchRadiusInvalid = "Enter a radius between 1 and 100 km.";
    public const string SearchPageInvalid = "That page does not exist.";
    public const string SearchLocationWait = "Finding your location...";
    public const string SearchLocationDone = "Location filled in. Set the radius and search.";
    public const string SearchLocationDenied = "The location could not be found. Enter the latitude and longitude yourself.";

    /// <summary>The distance on a card ("About 2.1 km away"): one decimal, from the approximate public point.</summary>
    public static string ApproxDistance(double km) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"About {km:0.0} km away");

    /// <summary>How many listings matched ("1 listing found", "30 listings found").</summary>
    public static string ListingsFound(int total) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{total} {(total == 1 ? "listing" : "listings")} found");

    // Contact consent (US-2).
    public const string PhoneInvalid = "Enter a valid phone number (7-15 digits, optional +)";
    public const string ContactNotShared = "The author has not shared contact details";
    public const string ContactSignIn = "Sign in to see contact details";
    public const string ContactThrottled = "Contact details are temporarily unavailable. Try again later.";
    public const string ContactUnavailable = "Contact details could not be loaded. Please try again in a moment.";
    public const string ContactYoursNotShared = "You do not share any contact details. Change this with Edit.";

    // Managing a listing (US-3).
    public const string ListingClosedNoEdit = "This listing is closed";
    public const string ListingRemovedNoEdit = "This listing was removed by a moderator";
    public const string ChangedElsewhere = "This listing was changed elsewhere. Reload and try again.";
    public const string FoundNeedsOnePhoto = "A found listing needs at least 1 photo";
    public const string OnlyActiveCanBeClosed = "Only an active listing can be closed.";
    public const string OnlyClosedCanBeReopened = "Only a closed listing can be reopened.";
    public const string ManageUnavailable = "This is temporarily unavailable. Please try again in a moment.";
    public const string CloseReasonRequired = "Choose a reason.";
    public const string DeleteWarning = "Deleting removes the listing and its photos for good. This cannot be undone.";

    // Reports (US-6).
    public const string ReportThanks = "Thank you, a moderator will review this";
    public const string AlreadyReported = "You have already reported this listing";
    public const string ReportOwnListing = "You cannot report your own listing.";
    public const string ReportLimit = "You have reached the limit of 10 reports per hour. Please try again later.";
    public const string ReportReasonRequired = "Choose a reason.";
    public const string ReportCommentTooLong = "Use at most five hundred characters.";
    public const string ReportListing = "Report listing";
    public const string SignInToReport = "Sign in to report";
    public const string ReportOnlyActive = "Only an active listing can be reported.";

    // Moderation (US-7).
    /// <summary>How many open reports a listing has ("1 open report", "3 open reports").</summary>
    public static string ReportCount(int count) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{count} open {(count == 1 ? "report" : "reports")}");

    public const string NoReportedListings = "No reported listings";
    public const string ModerationUnavailable = "Moderation is temporarily unavailable. Try again later.";
    public const string ModerationReasonRequired = "Enter a reason of at most five hundred characters.";
    public const string ModerationAlreadyRemoved = "This listing is already removed.";
    public const string ModerationNotRemoved = "This listing is not removed.";
    public const string ModerationNoOpenReports = "There are no open reports to dismiss.";
    public const string ModerationRemoved = "The listing was removed.";
    public const string ModerationRestored = "The listing was restored.";
    public const string ModerationRestoredAsClosed = "Restored as Closed: the author already has 20 Active listings. The author can reopen it later.";
    public const string ModerationDismissed = "The reports were dismissed.";
    public const string ModerationLink = "Moderation";
    public const string ModerateThisListing = "Moderate this listing";

    /// <summary>The words for a report reason (the story's wording).</summary>
    public static string ReportReasonText(string? reason) => reason switch
    {
        "OffensiveContent" => "Offensive content",
        "SpamOrScam" => "Spam or scam",
        "WrongOrFake" => "Wrong or fake information",
        "Other" => "Other",
        _ => string.Empty,
    };

    /// <summary>The words for what a moderator did (the audit trail).</summary>
    public static string AuditActionText(string? action) => action switch
    {
        "Removed" => "Removed",
        "Restored" => "Restored",
        "ReportsDismissed" => "Reports dismissed",
        _ => string.Empty,
    };

    /// <summary>The audit trail line for the status a restore ended with ("Now Closed - active limit reached").</summary>
    public static string AuditOutcomeText(string? resultingStatus, bool activeLimitApplied) => (resultingStatus, activeLimitApplied) switch
    {
        ("Closed", true) => "Now Closed - active limit reached",
        ("Active", _) => "Now Active",
        ("Closed", _) => "Now Closed",
        ("Removed", _) => "Now Removed",
        _ => string.Empty,
    };

    /// <summary>The words for how a report ended.</summary>
    public static string ReportResolutionText(string? resolution) => resolution switch
    {
        "Removed" => "Listing removed",
        "Restored" => "Listing restored",
        "Dismissed" => "Dismissed",
        _ => "Open",
    };

    /// <summary>A reason of a queue line with how many reports gave it ("Offensive content (2)").</summary>
    public static string ReportReasonCount(string? reason, int count) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{ReportReasonText(reason)} ({count})");

    /// <summary>The words for a close reason of the author's own listing (the story's wording: "Reunited with my pet").</summary>
    public static string CloseReasonText(string? reason) => reason switch
    {
        "Reunited" => "Reunited with my pet",
        "FoundElsewhere" => "Found elsewhere",
        "NoLongerSearching" => "No longer searching",
        "Other" => "Other",
        _ => string.Empty,
    };

    /// <summary>The 429 message of the listing form with the wait written out ("45 seconds").</summary>
    public static string ListingThrottled(string wait) => $"Too many requests. Try again in {wait}.";

    /// <summary>The prefix of a photo error when several photos were sent ("Photo 2: ...").</summary>
    public static string PhotoNumber(int number, string message) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Photo {number}: {message}");

    /// <summary>The alternative text of a gallery photo ("Photo 1 of 3 of a found cat").</summary>
    public static string PhotoAlt(int number, int total, string description) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Photo {number} of {total} of {description}");

    // ---- Possible matches (FEAT-017): the redirect page, the section on the listing page and the badge in "My listings" ----

    public const string PossibleMatchHeadingLost = "Someone may have found your pet";
    public const string PossibleMatchHeadingFound = "Possible owner listing";
    public const string ChipMatchNotice = "The chip number matched. This is not proof; check the animal and contact the other person.";
    public const string SameMicrochip = "Same microchip";
    public const string OpenMyListing = "Open my listing";
    public const string NotTheSameAnimal = "Not the same animal";
    public const string PossibleMatchesHeading = "Possible matches";
    public const string RemovedFromList = "Removed from the list";
    public const string UndoDismissal = "Undo";
    public const string MatchActionFailed = "That did not work. Try again in a moment.";
    public const string NoLikelyMatches = "No likely matches yet. We will keep looking as new listings arrive.";
    public const string AiSuggestionsHeading = "AI suggestions - may be wrong";
    public const string WhyThisMatch = "Why this match";
    public const string StaffMatchesHeading = "Matches (staff)";
    public const string StaffMatchesUnavailable = "The matches could not be loaded right now.";
    public const string AnalysisPending = "We are still analysing your photo.";
    public const string AnalysisUnusable = "We could not use this photo; add a clearer photo.";
    public const string AnalysisFailed = "The analysis did not finish. We will try again later.";
    public const string AnalysisDisabled = "AI suggestions are switched off for now.";
    public const string AnalysisNotStartedChipMatch = "A listing with the same microchip was found. AI photo analysis is not started.";
    public const string AnalysisUnavailable = "AI suggestions are not available right now.";
    public const string DifferentAnimalNotice = "One of your photos seems to show a different animal and is not used.";

    /// <summary>"and 3 more" under the cards of the redirect page.</summary>
    public static string AndMore(int count) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"and {count} more");

    /// <summary>The label of the "n possible matches" badge in "My listings".</summary>
    public static string PossibleMatchesBadge(int count) =>
        count == 1 ? "1 possible match" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{count} possible matches");

    /// <summary>The accessible label of the badge ("1 possible match for Lost dog - Kaunas").</summary>
    public static string PossibleMatchesBadgeLabel(int count, string? title) => $"{PossibleMatchesBadge(count)} for {title}";

    /// <summary>The words for a reason code of a match; unknown codes give <see langword="null"/> and are not shown.</summary>
    public static string? MatchReasonText(string? code) => code switch
    {
        "SameMicrochip" => SameMicrochip,
        "SameSpecies" => "Same species",
        "SimilarAppearance" => "Similar appearance",
        "VerySimilarAppearance" => "Very similar appearance",
        "Nearby" => "Nearby",
        "CloseInTime" => "Close in time",
        _ => null,
    };

    /// <summary>The words for a distance band of a match; an unknown band gives <see langword="null"/>.</summary>
    public static string? DistanceBandText(string? band) => band switch
    {
        "Under1Km" => "Less than 1 km away",
        "From1To5Km" => "1 to 5 km away",
        "From5To20Km" => "5 to 20 km away",
        "Over20Km" => "More than 20 km away",
        _ => null,
    };

    /// <summary>"Same day", "1 day apart", "3 days apart".</summary>
    public static string DaysApartText(int days) => days switch
    {
        <= 0 => "Same day",
        1 => "1 day apart",
        _ => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{days} days apart"),
    };

    /// <summary>The text for the analysis state of the author's matches; <see langword="null"/> for a state with nothing to say (Analysed).</summary>
    public static string? AnalysisStateText(string? state) => state switch
    {
        "Analysed" => null,
        "Pending" or "Analysing" or "Held" => AnalysisPending,
        "Unusable" => AnalysisUnusable,
        "Failed" => AnalysisFailed,
        "Disabled" => AnalysisDisabled,
        "NotStartedChipMatch" => AnalysisNotStartedChipMatch,
        "Unavailable" => AnalysisUnavailable,
        _ => AnalysisPending,
    };
}
