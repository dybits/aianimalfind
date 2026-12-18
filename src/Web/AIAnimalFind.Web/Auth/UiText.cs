using AIAnimalFind.Web.Main;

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
    public const string PageNotFound = "Page not found";

    // Notices.
    public const string SessionEnded = "Your session has ended. Please sign in again.";
    public const string GoogleHint = "Signed up with Google? Use the Google button instead.";
    public const string CanRetryNow = "You can try again now.";
    public const string SignedOutLocally = "You were signed out on this device.";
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
    public const string LatitudeInvalid = "Choose a place on the map or enter valid coordinates";
    public const string LongitudeInvalid = "Choose a place on the map or enter valid coordinates";
    public const string RadiusInvalid = "Enter a radius from 50 m to 10 000 m.";
    public const string AreaUnsafe = "Area contains characters that are not allowed.";
    public const string DescriptionUnsafe = "Description contains characters that are not allowed.";
    public const string BreedUnsafe = "Breed contains characters that are not allowed.";
    public const string ColourUnsafe = "Colour contains characters that are not allowed.";
    public const string DescriptionTooLong = "Description must be at most 2000 characters.";
    public const string BreedTooLong = "Breed must be at most 60 characters.";
    public const string ColourTooLong = "Colour must be at most 100 characters.";
    public const string ChipInvalid = "The chip number can have at most 23 letters and digits (spaces and dashes are ignored).";
    public const string ChipCharacters = "The chip number can contain only letters and digits.";
    public const string ChipHint = "Spaces and dashes are ignored.";
    public const string SizeInvalid = "Choose one of the listed sizes.";
    public const string CollarInvalid = "Choose one of the listed answers.";
    public const string SightingOnlyInvalid = "Only a found pet can be marked as only seen.";

    // Found: where the animal is now, and the sighting label (US-4).
    public const string SightingLabel = "Sighting - not in custody";
    public const string SightingCheckbox = "I only saw the animal, it is not in my custody";
    public const string WhereNowLegend = "Where is the animal now?";
    public const string WhereNowWithFinder = "With me";
    public const string WhereNowShelter = "At a shelter";
    public const string WhereNowVetClinic = "At a vet clinic";
    public const string WhereNowNameLabel = "Name of the shelter or clinic";
    public const string WhereNowNameHint = "Name of the shelter or clinic - not your address";
    public const string WhereNowQuestion = "Where is the animal now";
    public const string WhereNowPublicWithFinder = "With the finder";
    public const string WhereNowPublicShelter = "At a shelter";
    public const string WhereNowPublicVetClinic = "At a vet clinic";
    public const string WhereNowRequired = "Choose where the animal is now";
    public const string WhereNowNotAllowed = "Only a found animal in your care can have a place.";
    public const string ShelterNameRequired = "Enter the name of the shelter";
    public const string ClinicNameRequired = "Enter the name of the clinic";
    public const string WhereNowNameRequired = "Enter the name of the shelter or clinic";
    public const string WhereNowNameLength = "The name must be 2 to 100 characters.";
    public const string WhereNowNameUnsafe = "The name contains characters that are not allowed.";
    public const string AddAPhotoNotice = "Add a photo";
    public const string AddAPhotoNoticeDetail = "This found listing has no photo. Add at least 1 photo of the animal before you save other changes.";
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

    // Cold start (FEAT-019, ADR-0031): shown while the backend wakes up after an idle period.
    public const string WakingText = "The service is waking up, this can take up to a minute.";
    public const string WakingTryAgain = "Try again";
    public const string WakingFailed = "Something went wrong, please try again.";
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
    public const string SearchNearPlace = "Search near a place";
    public const string SearchNearHint = "Click the map, search for an address or place, or enter the coordinates and a radius. The point goes into the address of this page so you can share it; it is not saved anywhere else.";
    public const string SearchNearButton = "Search near this place";
    public const string SearchAddressSignIn = "Sign in to search by address";
    public const string SearchPlaceChooseLegend = "Choose a place to search from";
    public const string SearchLocationDenied = "The location could not be found. Enter the latitude and longitude yourself.";

    // Address search and the location picker (FEAT-008, US-1 and US-2).
    public const string PlaceSearchNoResults = "No places found. Click the map or try a different spelling.";
    public const string PlaceSearchUnavailable = "Address search is temporarily unavailable. Click the map instead.";
    public const string PlaceSearchThrottled = "Too many searches. Wait a minute.";
    public const string PlaceSearchTooShort = "Type at least 3 characters.";
    public const string PlaceSearchTooLong = "Use at most 100 characters.";
    public const string PlaceSearchSignIn = "Sign in to search for an address.";
    public const string PlaceSearchUnsafe = "Remove hidden or control characters from the search.";
    public const string PlaceSearchAttribution = "Search by OpenStreetMap Nominatim, (c) OpenStreetMap contributors";

    // The location picker (FEAT-008, US-1 and US-2).
    public const string PickerLegend = "Where was the pet lost or found?";
    public const string PickerHint = "Click the map, search for an address or place, or enter the coordinates. The exact point is not shown publicly.";
    public const string SearchAddressButton = "Find address";
    public const string SearchMapNeedsJavaScript = "The map needs JavaScript. Enter the address and press Find address, or type the coordinates and the radius.";
    public const string SearchMapNeedsJavaScriptAnonymous = "The map needs JavaScript. Type the coordinates and the radius.";
    public const string SearchPointLegend = "Search point";
    public const string PickerMapNeedsJavaScript = "The map needs JavaScript. Enter the address and press Search, or type the coordinates.";
    public const string PickerMapName = "Map: choose the place";
    public const string PickerMapInstruction = "Use the coordinates fields as an alternative to dragging the pin.";
    public const string PickerMarkerLabel = "Selected place";
    public const string PickerMapPrivacy = "The map is loaded from OpenStreetMap, which sees your IP address.";
    public const string PickerAttribution = "(c) OpenStreetMap contributors";
    public const string PickerSearchLabel = "Search address or place";
    public const string PickerSearchHint = "Type a street or place, not personal details.";
    public const string PickerSearchButton = "Search";
    public const string PickerChooseLegend = "Choose a place";
    public const string PickerChooseText = "Choose a place from the list.";
    public const string PickerChosenText = "Place chosen. Check the pin and the area name.";
    public const string PickerUseButton = "Use this place";
    public const string PickerPhotosAgain = "Photos you chose before the search are not kept. Choose them again before you publish.";
    public const string PickerLocationButton = "Use my current location";
    public const string PickerLocationWait = "Finding your location...";
    public const string PickerLocationDone = "Location filled in. Check the pin and set the radius.";
    public const string PickerLocationApproximate = "Location is approximate. Please check the pin.";
    public const string PickerLocationDenied = "We could not get your location. Click the map or search an address.";

    /// <summary>The field error for a refused search text.</summary>
    internal static string PlaceQueryProblem(AIAnimalFind.Web.Places.PlaceQueryProblem problem) => problem switch
    {
        AIAnimalFind.Web.Places.PlaceQueryProblem.TooShort => PlaceSearchTooShort,
        AIAnimalFind.Web.Places.PlaceQueryProblem.TooLong => PlaceSearchTooLong,
        _ => PlaceSearchUnsafe,
    };

    /// <summary>The distance on a card ("About 2.1 km away"): one decimal, from the approximate public point.</summary>
    public static string ApproxDistance(double km) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"About {km:0.0} km away");

    /// <summary>How many listings matched ("1 listing found", "30 listings found").</summary>
    public static string ListingsFound(int total) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{total} {(total == 1 ? "listing" : "listings")} found");

    // Private contacts (US-5): a listing carries no contact details; contact requests are a later feature.

    // Managing a listing (US-3).
    public const string ListingClosedNoEdit = "This listing is closed";
    public const string ListingRemovedNoEdit = "This listing was removed by a moderator";
    public const string ChangedElsewhere = "This listing was changed elsewhere. Reload and try again.";
    public const string FoundNeedsOnePhoto = "A found listing needs at least 1 photo";
    public const string OnlyActiveCanBeClosed = "Only an active listing can be closed.";
    public const string OnlyClosedCanBeReopened = "Only a closed listing can be reopened.";
    public const string ManageUnavailable = "This is temporarily unavailable. Please try again in a moment.";
    public const string CloseReasonRequired = "Choose a reason.";
    public const string DeleteWarning = "This cannot be undone. Your listing and photos are deleted; reports keep only ids and a reason code, and moderators' own records of their actions stay.";

    // Automatic deletion of closed listings (FEAT-028): the date is shown to the author from the day the listing is closed; after the warning e-mail also how to keep it.
    public static string RetentionDeleteNotice(DateOnly day) => $"Will be deleted on {day.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}";

    public const string RetentionKeepHint = "Reopen to keep it";

    // Publishing needs a verified e-mail address (FEAT-028, US-6): the same notice style and link as the contact form.
    public const string PublishNeedsVerifiedEmail = "Verify your e-mail address to publish a listing";
    public const string PublishVerifyLinkText = "Verify your e-mail";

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

    // Matching feedback (FEAT-034).
    public const string MatchFeedbackLink = "Matching feedback";
    public const string MatchFeedbackCaption = "Matching feedback per ISO week (UTC)";
    public const string MatchFeedbackRule =
        "Rejected = current \"Not the same animal\" dismissals; confirmed = \"This is my pet\" / \"This is the pet I found\" confirmations. Weeks are ISO weeks in UTC.";
    public const string MatchFeedbackEmpty = "No match feedback yet";
    public const string MatchFeedbackSoFar = "so far";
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

    // Role management (FEAT-009). The wording of the story and the architecture; none of it comes from Auth (BR-7).
    public const string UsersHeading = "Users and roles";
    public const string UsersLink = "Users and roles";
    public const string UsersSearchLabel = "Search by email";
    public const string UsersRoleFilterLabel = "Role";
    public const string UsersSearchButton = "Search";
    public const string UsersQueryTooShort = "Enter at least 3 characters of the email";
    public const string UsersQueryTooLong = "Email is too long (max 254 characters)";
    public const string UsersRequestInvalid = "That request was not valid";
    public const string UsersCheckSearch = "Check the search and try again";
    public const string UsersEmpty = "No users found for that email";
    public const string UsersEmptyFiltered = "No users found";
    public const string UsersClearSearch = "Clear the search";
    public const string UsersNotInList = "User not found in this list, search again";
    public const string UsersUnavailable = "Temporarily unavailable, try again.";
    public const string UsersTooManyRequests = "Too many requests, wait a moment.";
    public const string UsersNoLongerExists = "That user no longer exists.";
    public const string UsersLastAdmin = "The last Admin cannot be removed.";
    public const string UsersNotEligible = "This user cannot be promoted: their e-mail address is not proven. The list has been reloaded.";
    public const string UsersStaffRolesLabel = "Staff roles";
    public const string UsersStaffEligible = "Can be granted";
    public const string UsersStaffEmailNotVerified = "Not possible: e-mail not verified";
    public const string UsersStaffGoogleNotAuthoritative = "Not possible: Google does not vouch for this address";
    public const string UsersStaffUnknown = "Not possible right now";
    public const string UsersHintEmailNotVerified = "Cannot be promoted until the user opens the verification link we sent (they can ask for a new one after signing in).";
    public const string UsersHintGoogleNotAuthoritative = "Cannot be promoted: this account was created with Google from an address Google does not vouch for (not Gmail and not the organisation's own Google Workspace domain).";
    public const string UsersSignInCheck = "Make sure the person can sign in to this account before granting a staff role.";
    public const string UsersHintUnknown = "Cannot be promoted right now. Reload the page.";
    public const string UsersChangeInProgress = "Another role change is in progress. Try again.";
    public const string UsersOwnAdminWarning = "You will lose Admin access and be signed out.";
    public const string UsersOwnModeratorWarning = "You will be signed out.";
    public const string UsersConfirmCancel = "Cancel";
    public const string UsersTheUser = "The user";
    public const string UsersTheUserLower = "the user";
    public const string UsersPreviousPage = "Previous page";
    public const string UsersNextPage = "Next page";

    /// <summary>The words for the effect of a grant on the target.</summary>
    public const string UsersGrantEffect = "They will see it at their next sign-in or session refresh (within 15 minutes at most).";

    /// <summary>The note on the person's own revoke; shown after the grant text of the architecture is chosen by the page.</summary>
    public const string UsersRevokeEffect = "Their sessions were ended if they held it.";

    /// <summary>"Moderator granted to the email. They will see it ..." (the email comes from the re-read list, never from the form).</summary>
    public static string UsersGranted(string? email, string role) =>
        $"{role} granted to {(string.IsNullOrWhiteSpace(email) ? UsersTheUserLower : email)}. {UsersGrantEffect}";

    /// <summary>"the email no longer has Moderator. Their sessions were ended if they held it." - the same text for an applied and a repeated revoke.</summary>
    public static string UsersRevoked(string? email, string role) =>
        $"{(string.IsNullOrWhiteSpace(email) ? UsersTheUser : email)} no longer has {role}. {UsersRevokeEffect}";

    /// <summary>The 429 text with the wait ("Too many requests, wait a moment. Try again in 17 seconds.").</summary>
    public static string UsersTooManyRequestsWait(string wait) => $"{UsersTooManyRequests} Try again in {wait}.";

    /// <summary>"Grant Moderator" / "Revoke Admin" - the label of a button.</summary>
    public static string UsersActionLabel(string action, string role) => $"{(action == "grant" ? "Grant" : "Revoke")} {role}";

    /// <summary>The confirm question of a change.</summary>
    public static string UsersConfirmQuestion(string action, string role, string email) =>
        $"{(action == "grant" ? "Grant" : "Revoke")} {role} {(action == "grant" ? "to" : "from")} {email}?";

    /// <summary>"N users" in the list header.</summary>
    public static string UsersTotal(int total) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{total} {(total == 1 ? "user" : "users")}");

    // The account page (FEAT-038). Texts of the tag card and of the first sheet; the numbers are counted from the lists Web reads (AccountOverview).
    public const string AccountWelcome = "Welcome";
    public const string AccountWelcomeBack = "Welcome back";
    public const string AccountEmailVerified = "E-mail verified";
    public const string AccountEmailNotVerified = "E-mail not verified";
    public const string AccountOnBoard = "On the board";
    public const string AccountToAnswer = "To answer";
    public const string AccountNotAvailable = "not available";
    public const string AccountNewListing = "New listing";
    public const string AccountFirstSteps = "First steps";
    public const string AccountWaitingForYou = "Waiting for you";
    public const string AccountYourListings = "Your listings";
    public const string AccountNothingWaiting = "Nothing is waiting for you right now. Look-alikes found by our AI are on the page of each listing.";
    public const string AccountNoActiveListings = "You have no active listings.";
    public const string AccountVerifyTitle = "Verify your e-mail";
    public const string AccountVerifyText = "Then you can publish listings and contact other users.";
    public const string AccountVerifyAction = "Verify";
    public const string AccountLostTitle = "Lost a pet?";
    public const string AccountLostText = "Put up a poster with a photo. We look for matches.";
    public const string AccountFoundTitle = "Found a pet?";
    public const string AccountFoundText = "Show where you saw it. The owner may be looking.";
    public const string AccountStart = "Start";
    public const string AccountOpen = "Open";
    public const string AccountAllListings = "All my listings";
    public const string AccountSeeMatch = "See the match";
    public const string AccountSeeListings = "See my listings";
    public const string AccountAnswer = "Answer";
    public const string AccountMatchesUnknownTitle = "New possible matches";
    public const string AccountRequestsOpenList = "Open the list to see the dates.";

    /// <summary>"1 possible match" or "n possible matches".</summary>
    public static string AccountMatchesTitle(int count) =>
        count == 1 ? "1 possible match" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{count} possible matches");

    /// <summary>The title, or the title and the number of the other listings that have a new match.</summary>
    public static string AccountMatchesWho(string? title, int listings) =>
        listings <= 1 ? title ?? string.Empty : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{title} and {listings - 1} other {(listings == 2 ? "listing" : "listings")}");

    /// <summary>"1 contact request", "n contact requests", or "n+ contact requests" when the page cannot prove the number.</summary>
    public static string AccountRequestsTitle(AccountCount count) =>
        count is { Count: 1, IsComplete: true } ? "1 contact request"
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{count.Count}{(count.IsComplete ? string.Empty : "+")} contact requests");

    /// <summary>A number of the tag card: "n", or "n+" when the page cannot prove the number.</summary>
    public static string AccountNumber(AccountCount count) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{count.Count}{(count.IsComplete ? string.Empty : "+")}");

    // Delete my account (FEAT-010). The wording of the story (US-1, US-3, US-4) and the architecture; none of it comes from Auth.
    public const string AccountDeleteLink = "Delete my account";
    public const string AccountDeleteHeading = "Delete my account";
    public const string AccountDeleteBack = "Back to your account";
    public const string AccountDeleteWarning = "This is permanent. It cannot be undone and nobody can restore your account.";
    public const string AccountDeleteWhatIsDeleted = "What will be deleted";
    public const string AccountDeleteWhatIsKept = "What is kept";
    public const string AccountDeleteBackupNote = "Backups may keep copies for up to 7 days.";
    public const string AccountDeleteDeletedAccount = "Your account and sign-in details: email, password and Google link";
    public const string AccountDeleteDeletedListings = "All your listings, open or closed";
    public const string AccountDeleteDeletedPhotos = "All photos of your listings";
    public const string AccountDeleteDeletedReportTexts = "The comments of the reports you filed";
    public const string AccountDeleteDeletedContactRequests = "Your contact requests, sent and received";
    public const string AccountDeleteKeptAudit = "Moderation and audit entries, which carry only an anonymous id and no name or email";
    public const string AccountDeleteKeptEmail = "Your email address, only to send you one confirmation email. It is deleted when the email is sent, at the latest 24 hours after your data is erased.";
    public const string AccountDeleteKeptReports = "Reports you filed on other people's listings stay in the moderation queue, shown as from a deleted user";
    public const string AccountDeleteKeptLogs = "Server logs (account events with a shortened e-mail address and an IP address), which age out on their own schedule";
    public const string AccountDeletePasswordLabel = "Your current password";
    public const string AccountDeleteWordLabel = "Type DELETE to confirm";
    public const string AccountDeleteWordHint = "You signed in with Google and have no password, so type the word DELETE in capital letters.";
    public const string AccountDeleteButton = "Delete my account permanently";
    public const string AccountDeleteCancel = "Cancel";
    public const string AccountDeletePasswordWrong = "The password is incorrect.";
    public const string AccountDeleteWordWrong = "Type DELETE to confirm.";
    public const string AccountDeleteLastAdmin = "You are the last Admin. Make another user an Admin first.";
    public const string AccountDeleteLastAdminLink = "Go to users and roles";
    public const string AccountDeleteTryAgain = "Could not delete right now. Try again.";
    public const string AccountDeleteRequestInvalid = "That request was not valid. Reload the page and try again.";
    public const string AccountDeleteTooManyAttempts = "Too many attempts.";
    public const string AccountDeleteInfoUnavailable = "Could not load this page right now. Try again in a moment.";

    /// <summary>"Too many attempts. Try again in 15 minutes." / without a known wait: "Too many attempts. Try again later."</summary>
    public static string AccountDeleteTooManyAttemptsWait(string? wait) =>
        wait is null ? $"{AccountDeleteTooManyAttempts} Try again later." : $"{AccountDeleteTooManyAttempts} Try again in {wait}.";

    public const string AccountDeletedHeading = "Your account and data were deleted";
    public const string AccountDeletedNoLongerSignedIn = "You are signed out everywhere and cannot sign in with this account any more.";
    public const string AccountDeletedMailNote = "If your account had a confirmed email address, you will also get one short confirmation email. It can take a while and may land in your spam folder. Your account and data are deleted either way.";
    public const string AccountDeletedHome = "Back to the home page";
    public const string AccountDeletedRegister = "Create a new account";

    /// <summary>"Deleted on 27 October 2026, 10:15 UTC." (the time comes from the redirect and is shown only when it is a valid past time).</summary>
    public static string AccountDeletedAt(DateTimeOffset at) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Deleted on {at.UtcDateTime:d MMMM yyyy, HH:mm} UTC.");

    public const string DeletedUser = "deleted user";

    // FEAT-013 e-mail verification (wording of the approved story). The address is only ever shown masked.
    public const string VerificationBannerText = "Verify your e-mail to publish listings and contact other users";
    public const string VerificationBannerLink = "Verify now";

    // FEAT-040: the removal rule where no account is known (the register page). N is the Web setting AccountRemoval:PeriodDays, the same number as Auth's.
    /// <summary>The hint under the register button: "After registering with a password, verify your e-mail within 7 days or the account is deleted."</summary>
    public static string RegisterRemovalHint(int days) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"After registering with a password, verify your e-mail within {days} days or the account is deleted.");

    /// <summary>Under "Your account was created. Please sign in." when the automatic sign-in after registering failed.</summary>
    public static string RegisterRemovalReminder(int days) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Verify your e-mail within {days} days or the account is deleted.");
    public const string VerificationHeading = "Verify your e-mail";
    public const string VerificationAlreadyVerified = "Already verified";
    public const string VerificationVerified = "Your e-mail is verified";
    public const string VerificationLinkExpired = "This link has expired";
    public const string VerificationLinkNoLongerValid = "This link is no longer valid";
    public const string VerificationLinkInvalid = "This link is not valid";
    public const string VerificationResendHint = "Request a new link";
    public const string VerificationResendButton = "Resend verification e-mail";
    public const string VerificationResendSent = "If your address needs verification, we sent a link";
    public const string VerificationCooldown = "Wait 60 seconds before requesting another link";
    public const string VerificationHourlyLimit = "You requested too many links. You can try again later.";
    public const string VerificationTryAgainInAFewMinutes = "We could not send the mail now. Try again in a few minutes";
    public const string VerificationNotSentAtRegistration = "We could not send the mail now. Try again in a few minutes";
    public const string VerifyEmailHeading = "Confirm your e-mail address";
    public const string VerifyEmailExplain = "Press the button to confirm that this is your e-mail address.";
    public const string VerifyEmailButton = "Confirm my e-mail address";
    public const string VerifyEmailSignInToResend = "Sign in to request a new link.";
    public const string VerifyEmailGoToAccount = "Go to your account";
    public const string VerifyEmailGoToSignIn = "Sign in";
    public const string VerifyContactFirst = "Verify your e-mail first";
    public const string VerifyContactLink = "Verify your e-mail";
    public const string VerifyContactToContact = "Verify your e-mail to contact other users";

    /// <summary>"We sent a verification link to a***@example.com" (the address masked).</summary>
    public static string VerificationSentTo(string maskedAddress) => $"We sent a verification link to {maskedAddress}";

    /// <summary>"Your address is a***@example.com" shown on the status page (masked).</summary>
    public static string VerificationAddressLine(string maskedAddress) => $"Address: {maskedAddress}";

    // FEAT-014 (site design): the filter chips of the search page. A chip never shows an address or coordinates.
    public const string ActiveFiltersLabel = "Active filters";
    public const string RemoveFilter = "remove filter";
    public const string CoordinatesInstead = "Enter coordinates instead";
    public const string FirstPage = "First page";

    // Create account: the second password field (FEAT-014, slice 9). The comparison is made in Web; the second value goes nowhere else.
    public const string PasswordAgainLabel = "Enter your password again";
    public const string PasswordAgainRequired = "Enter your password again.";
    public const string PasswordsDoNotMatch = "The passwords do not match. Please enter both again.";

    // The side panel of the sign-in pages.
    public const string AuthSideTitle = "Your contact details stay off listings.";
    public const string AuthSideLocation = "The exact point of a listing is not shown publicly.";
    public const string AuthSideEmail = "Your e-mail goes to another user only if both people agree.";

    // The listing form (FEAT-014): steps, folded questions, the wait wording of an upload.
    public const string StepPhotos = "Photos";
    public const string StepPet = "The pet";
    public const string PostingLost = "Posting a lost pet";
    public const string PostingFound = "Posting a found pet";

    // FEAT-039: the poster of the listing form (words on the plate, the heading of the page, the short questions of the prototype the human chose).
    public const string PosterWordLost = "LOST";
    public const string PosterWordFound = "FOUND";
    public const string NewListingHeading = "New listing";
    public const string EditListingHeading = "Edit listing";
    public const string TypeQuestion = "Is the pet lost or found?";
    public const string TypeLostFace = "Lost";
    public const string TypeFoundFace = "Found";
    public const string WhoIsIt = "Who is it?";
    public const string DateLost = "When was it lost?";
    public const string DateFound = "When was it found?";
    public const string DateNeutral = "Date the pet was lost or found";
    public const string PlaceLost = "Last seen here";
    public const string PlaceFound = "Found here";
    public const string PhotoHintFound = "A found pet needs at least one photo.";
    public const string PhotoHintLost = "A photo helps others recognise the animal.";
    public const string WhereNowSightingPill = "I only saw it";
    public const string WhereNowHint = "Only for a found pet. A photo of the animal is still needed.";
    public const string PickerTipLost = "Click the map where it was last seen";
    public const string PickerTipFound = "Click the map where it was found";
    public const string PickerTipNeutral = "Click the map to choose the place";
    public const string RadiusLabel = "How far could it be?";
    public const string RadiusLabelUnit = ", in metres";
    public const string RadiusSliderName = "Radius, from 50 to 10 000 metres";
    public const string ChoosePhotos = "Choose photos";
    public const string NoteHeading = "What to fill in";
    public const string NoteProgress = "{n} of {m} filled in";
    public const string NoteReady = "Ready to hang";
    public const string NoteDone = "done";
    public const string NoteMissing = "missing";
    public const string NoteOptional = "optional";
    public const string NoteType = "Lost or found";
    public const string NotePhoto = "Photo";
    public const string NotePhotoLost = "Photo helps most";
    public const string NoteSpecies = "Species";
    public const string NoteDate = "Date";
    public const string NoteDescription = "Description";
    public const string NotePlace = "Place on the map";
    public const string NoteArea = "Area name";
    public const string NoteWhere = "Where it is now";
    public const string MoreDetailsSummary = "More details that help people recognise them (optional)";
    public const string Publishing = "Publishing, please wait...";
    public const string Saving = "Saving, please wait...";

    // Home. The h1 replaces the product name (audit P4): a visitor sees at once what to do.
    public const string HomeHeadingLineOne = "Lost a pet? Found one?";
    public const string HomeHeadingLineTwo = "Start here.";
    public const string HomeLostSub = "Post a photo and the area where you last saw them.";
    public const string HomeFoundSub = "Tell the owner where the animal is now.";
    public const string HomeStart = "Start";
    public const string HomeBrowse = "Browse listings";
    public const string HomeRecentHeading = "Recently posted";
    public const string HomePrivacyLabel = "Privacy";
    public const string HomePromiseLocationTitle = "Your exact location is not shown publicly.";
    public const string HomePromiseLocationText = "The public page shows an approximate area.";
    public const string HomePromiseEmailTitle = "Your e-mail is not shown on listings.";
    public const string HomePromiseEmailText = "It is shared only if both people agree to a contact request.";
    public const string BackToListings = "Back to listings";
    public const string ApproximateAreaLabel = "Approximate area";

    // FEAT-035: the redesigned listing page.
    public const string DescriptionHeading = "Description";
    public const string DetailsHeading = "Details";
    public const string ShowFullDescription = "Show full description";
    public const string ShowLessDescription = "Show less";
    public const string OwnerNoDescriptionHint = "No description yet. Add marks, habits or what the animal was wearing. It helps people recognise it and helps to find matches.";
    public const string DescriptionCutNotice = "Your text was too long, so the end was cut off at 2000 characters.";
    // FEAT-035, slice 8: the page of the cat under the lamp (not found, no longer active, something went wrong).
    public const string NotFoundLead = "We looked everywhere, but this page has run away. The address may be wrong or old.";
    public const string ListingGoneLead = "The pet may already be home. Have a look at the other listings.";
    public const string SomethingWentWrong = "Something went wrong";
    public const string SomethingWentWrongLead = "It is not you, it is us. Please try again in a moment.";
    public const string BrowseListingsButton = "Browse listings";
    public const string GoToHomePage = "Go to the home page";
    public const string TryAgain = "Try again";
    public const string GalleryLabel = "Photos";
    public const string GalleryClose = "Close the photos";
    public const string GalleryPrevious = "Previous photo";
    public const string GalleryNext = "Next photo";
    public const string NearbyBrowseAll = "Browse all";
    /// <summary>"98% match": the accessible name of the percentage ring.</summary>
    public static string MatchRingLabel(int percent) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{percent}% match");

    public const string YourListingCaption = "Your listing";
    public const string YourPhotoAlt = "Your photo";
    public const string PutBack = "Put back";

    /// <summary>"Other dogs near here" / "Other cats near here" / "Other animals near here": the filter is always the exact species.</summary>
    public static string NearbyHeading(string? species) => species switch
    {
        "Dog" => "Other dogs near here",
        "Cat" => "Other cats near here",
        _ => "Other animals near here",
    };

    /// <summary>"Not the same animal (2)": the collapsed list of the matches the author removed.</summary>
    public static string NotTheSameAnimalCount(int count) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{NotTheSameAnimal} ({count})");

    public const string MapNoteExactPlaceNotPublic = "The exact place is not public.";

    /// <summary>"Found in this area" / "Lost in this area": the heading of the map note.</summary>
    public static string MapHeading(string? type) => string.Equals(type, "Found", StringComparison.Ordinal) ? "Found in this area" : "Lost in this area";

    /// <summary>"Near Vilnius, Antakalnis, within about 500 m": the public place, in words. Without a radius it is just the area.</summary>
    public static string ApproximateArea(string? area, int? radiusMetres) => radiusMetres is { } metres
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Near {area}, within about {metres} m")
        : $"Near {area}";

    public static string FilterChipFrom(DateOnly day) =>
        "From " + day.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    public static string FilterChipTo(DateOnly day) =>
        "To " + day.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    public static string FilterChipWords(string words) => "\"" + words + "\"";

    /// <summary>"Within 10 km of the chosen point": the chosen point is never written as an address or as numbers.</summary>
    public static string FilterChipPoint(double? radiusKm) => radiusKm is { } km
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Within {km:0.##} km of the chosen point")
        : "Near the chosen point";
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
    public const string NoStrongMatches = "No strong matches yet. Less likely ones are hidden.";

    /// <summary>The control that adds the next group of weaker suggestions (FEAT-022): "Show less likely matches (3 more)".</summary>
    public static string ShowLessLikelyMatches(int hidden) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Show less likely matches ({hidden} more)");

    /// <summary>The count line of the matches list (FEAT-022), read out by screen readers: "Showing 2 matches · 3 less likely hidden".</summary>
    public static string ShowingMatches(int shown, int hidden)
    {
        var shownText = shown == 1 ? "Showing 1 match" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Showing {shown} matches");
        return hidden > 0 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{shownText} · {hidden} less likely hidden") : shownText;
    }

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
    public const string AnalysisNoPhoto = "Add a photo so we can look for matches.";
    public const string AddPhotoLink = "Add a photo";
    public const string DifferentAnimalNotice = "One of your photos seems to show a different animal and is not used.";

    /// <summary>"and 3 more" under the cards of the redirect page.</summary>
    public static string AndMore(int count) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"and {count} more");

    /// <summary>The label of the "n possible matches" badge in "My listings".</summary>
    public static string PossibleMatchesBadge(int count) =>
        count == 1 ? "1 possible match" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{count} possible matches");

    /// <summary>The accessible label of the badge ("1 possible match for Lost dog - Kaunas").</summary>
    public static string PossibleMatchesBadgeLabel(int count, string? title) => $"{PossibleMatchesBadge(count)} for {title}";

    /// <summary>The accessible name of the Edit button of a poster in "My listings" ("Edit Lost dog - Kaunas").</summary>
    public static string EditListingLabel(string? title) => $"Edit {title}";

    /// <summary>The accessible name of the Close button of a poster in "My listings".</summary>
    public static string CloseListingLabel(string? title) => $"Close {title}";

    /// <summary>The accessible name of the Open button of a row of the sheet in "My listings".</summary>
    public static string OpenListingLabel(string? title) => $"Open {title}";

    /// <summary>The label of the list of active posters in "My listings".</summary>
    public const string ActiveListingsLabel = "Active listings";

    /// <summary>The heading of the dashed tile and of the plain buttons after the last active poster in "My listings".</summary>
    public const string AnotherAnimal = "Another animal?";

    /// <summary>The heading of the sheet with the Closed and Removed listings in "My listings".</summary>
    public const string ClosedAndRemovedHeading = "Closed and removed";

    /// <summary>The words for a reason code of a match; unknown codes give <see langword="null"/> and are not shown.</summary>
    public static string? MatchReasonText(string? code) => code switch
    {
        "SameMicrochip" => SameMicrochip,
        "SameSpecies" => "Same species",
        "SimilarAppearance" => "Similar appearance",
        "VerySimilarAppearance" => "Very similar appearance",
        "Nearby" => "Nearby",
        "CloseInTime" => "Close in time",
        "DifferentColour" => "Different colour",
        "DifferentSize" => "Different size",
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
        "NoPhoto" => AnalysisNoPhoto,
        "Unavailable" => AnalysisUnavailable,
        _ => AnalysisUnavailable,
    };
}
