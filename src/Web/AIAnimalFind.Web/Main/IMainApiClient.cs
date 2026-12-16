using AIAnimalFind.Web.Hosting.ColdStart;

namespace AIAnimalFind.Web.Main;

/// <summary>One uploaded photo, not yet read. The content is opened only when the request is sent and is streamed, never buffered.</summary>
/// <param name="Open">Opens the file for reading.</param>
/// <param name="Length">The size in bytes.</param>
internal sealed record PhotoFile(Func<Stream> Open, long Length);

/// <summary>The text fields of a new listing (the exact multipart field names of Main) and its photos.</summary>
/// <param name="Fields">Field name to value; a field without a value is not sent.</param>
/// <param name="Photos">The photos in upload order.</param>
internal sealed record NewListingRequest(IReadOnlyDictionary<string, string> Fields, IReadOnlyList<PhotoFile> Photos);

/// <summary>The edit form: the text fields (without type and species), the photos to remove and the new files.</summary>
/// <param name="ListingId">The listing being edited.</param>
/// <param name="Fields">Field name to value; a field without a value is not sent.</param>
/// <param name="RemovePhotoIds">The photos to remove.</param>
/// <param name="Photos">The new files in upload order.</param>
internal sealed record EditListingRequest(Guid ListingId, IReadOnlyDictionary<string, string> Fields, IReadOnlyList<Guid> RemovePhotoIds, IReadOnlyList<PhotoFile> Photos);

/// <summary>
/// The calls Web makes to the Main API (ADR-0014). Each returns a typed <see cref="MainResult{T}"/>; no exception text, body or token
/// leaves the implementation, and nothing is retried. The Bearer token is the session's access token and is sent only when the
/// person is signed in.
/// </summary>
internal interface IMainApiClient
{
    /// <summary><c>POST /api/listings</c> (multipart); success is 201. Uses <c>MainApi:UploadTimeout</c>.</summary>
    Task<MainResult<ListingDetailsWire>> CreateListingAsync(NewListingRequest request, CancellationToken cancellationToken);

    /// <summary><c>PUT /api/listings/{id}</c> (multipart); success is 200. Uses <c>MainApi:UploadTimeout</c>.</summary>
    Task<MainResult<ListingDetailsWire>> EditListingAsync(EditListingRequest request, CancellationToken cancellationToken);

    /// <summary><c>POST /api/listings/{id}/close</c> with the reason (Reunited, FoundElsewhere, NoLongerSearching, Other); success is 200.</summary>
    Task<MainResult<ListingDetailsWire>> CloseListingAsync(Guid id, string reason, CancellationToken cancellationToken);

    /// <summary><c>POST /api/listings/{id}/reopen</c>; success is 200.</summary>
    Task<MainResult<ListingDetailsWire>> ReopenListingAsync(Guid id, CancellationToken cancellationToken);

    /// <summary><c>DELETE /api/listings/{id}</c>; success is 204 (the value carries nothing).</summary>
    Task<MainResult<bool>> DeleteListingAsync(Guid id, CancellationToken cancellationToken);

    /// <summary><c>GET /api/listings/{id}</c>; the Bearer token (if any) only lets Main recognise the author.</summary>
    Task<MainResult<ListingDetailsWire>> GetListingAsync(Guid id, CancellationToken cancellationToken);

    /// <summary><c>GET /api/listings</c>: the public search. The query string is built from the typed request only; anyone may call it.</summary>
    Task<MainResult<ListingPageWire>> SearchListingsAsync(SearchListingsRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// The same public search, sent <b>without</b> the viewer's Authorization header, for an answer that is stored and shown to everyone (the recent
    /// listings of Home). The forwarded address stays, so Main's per-address search limit is charged to whoever caused the refill.
    /// </summary>
    Task<MainResult<ListingPageWire>> SearchListingsAnonymousAsync(SearchListingsRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// The same public search for the "other animals near here" block of a listing page (FEAT-035): anonymous like <see cref="SearchListingsAnonymousAsync"/>, with its own
    /// operation name in the logs and metrics. The caller passes a token with its own short time limit; a cancellation of that token is never counted as a slow Main.
    /// </summary>
    Task<MainResult<ListingPageWire>> SearchNearbyAsync(SearchListingsRequest request, CancellationToken cancellationToken);

    /// <summary><c>POST /api/listings/{id}/reports</c> with the reason (OffensiveContent, SpamOrScam, WrongOrFake, Other) and an optional comment; success is 201.</summary>
    Task<MainResult<ReportedWire>> ReportListingAsync(Guid id, string reason, string? comment, CancellationToken cancellationToken);

    /// <summary><c>GET /api/moderation/reports</c>; a Moderator or Admin (Main asks Auth for the current role on every call).</summary>
    Task<MainResult<ModerationQueueWire>> GetModerationQueueAsync(int page, int pageSize, CancellationToken cancellationToken);

    /// <summary><c>GET /api/moderation/match-feedback/weekly</c>: confirmations and rejections of the last 12 ISO weeks; a Moderator or Admin (FEAT-034).</summary>
    Task<MainResult<MatchFeedbackWeeklyWire>> GetMatchFeedbackWeeklyAsync(CancellationToken cancellationToken);

    /// <summary><c>GET /api/moderation/listings/{id}</c>: the staff view of a listing in any status.</summary>
    Task<MainResult<StaffListingWire>> GetStaffListingAsync(Guid id, CancellationToken cancellationToken);

    /// <summary><c>POST /api/moderation/listings/{id}/remove</c> with a reason of 1 to 500 characters; success is 200.</summary>
    Task<MainResult<StaffListingWire>> RemoveListingAsync(Guid id, string reason, CancellationToken cancellationToken);

    /// <summary><c>POST /api/moderation/listings/{id}/restore</c> with a reason of 1 to 500 characters; success is 200.</summary>
    Task<MainResult<StaffListingWire>> RestoreListingAsync(Guid id, string reason, CancellationToken cancellationToken);

    /// <summary><c>POST /api/moderation/listings/{id}/dismiss-reports</c> with a reason of 1 to 500 characters; success is 200.</summary>
    Task<MainResult<StaffListingWire>> DismissReportsAsync(Guid id, string reason, CancellationToken cancellationToken);

    /// <summary><c>GET /api/my/listings</c>; needs a signed-in person.</summary>
    Task<MainResult<MyListingsWire>> GetMyListingsAsync(int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>
    /// <c>GET /api/my/listings?page=1&amp;pageSize=50</c> for the account page (FEAT-038): the same read as <see cref="GetMyListingsAsync"/>, with the cold-start read mode (a sleeping Main
    /// answers <c>Waking</c>) and the Bearer token. Active listings come first, so one page gives the true count.
    /// </summary>
    Task<MainResult<MyListingsWire>> GetMyListingsForAccountAsync(CancellationToken cancellationToken);

    /// <summary><c>GET /api/my/contact-requests?box=received&amp;page=1</c> for the account page (FEAT-038): the same read as <see cref="GetContactRequestsAsync"/> in the cold-start read mode (a sleeping Main answers <c>Waking</c> after <c>NoticeAfter</c>, later views at once).</summary>
    Task<MainResult<ContactRequestPageWire>> GetReceivedRequestsForAccountAsync(CancellationToken cancellationToken);

    /// <summary><c>GET /api/my/email-preferences</c> for the account page (FEAT-038): the same read as <see cref="GetEmailPreferencesAsync"/> in the cold-start read mode.</summary>
    Task<MainResult<EmailPreferencesWire>> GetEmailPreferencesForAccountAsync(CancellationToken cancellationToken);

    /// <summary><c>GET /api/my/email-preferences</c> (FEAT-025): the signed-in person's e-mail choices.</summary>
    Task<MainResult<EmailPreferencesWire>> GetEmailPreferencesAsync(CancellationToken cancellationToken);

    /// <summary><c>PUT /api/my/email-preferences</c> (FEAT-025) with the AI-match choice; success is 200.</summary>
    Task<MainResult<EmailPreferencesWire>> SetEmailPreferencesAsync(bool aiMatchEmails, CancellationToken cancellationToken);

    /// <summary><c>GET /api/listings/{id}/contact-eligibility</c> (FEAT-011): what the signed-in person may do about this listing. Never 404.</summary>
    Task<MainResult<ContactEligibilityWire>> GetContactEligibilityAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary><c>POST /api/contact-requests</c> (FEAT-011) with the listing, 1 to 3 own listings and the consent; success is 201.</summary>
    Task<MainResult<ContactRequestCreatedWire>> CreateContactRequestAsync(CreateContactRequestWire request, CancellationToken cancellationToken);

    /// <summary><c>GET /api/my/contact-requests?box=received|sent&amp;page=</c> (FEAT-011): a page of 20, newest first.</summary>
    Task<MainResult<ContactRequestPageWire>> GetContactRequestsAsync(string box, int page, CancellationToken cancellationToken);

    /// <summary><c>GET /api/my/contact-requests/summary</c> (FEAT-011): the number of open requests waiting for the person's answer. Cold-start read mode since FEAT-038: a failure, <c>Waking</c> included, only means "no number".</summary>
    Task<MainResult<ContactSummaryWire>> GetContactSummaryAsync(CancellationToken cancellationToken);

    /// <summary><c>GET /api/my/contact-requests/{id}</c> (FEAT-011): the author's or the requester's view; a stranger gets 404.</summary>
    Task<MainResult<ContactRequestDetailWire>> GetContactRequestAsync(Guid id, CancellationToken cancellationToken);

    /// <summary><c>POST /api/my/contact-requests/{id}/accept</c> (FEAT-011, author only); success is 200, also when it was answered already.</summary>
    Task<MainResult<ContactAnswerWire>> AcceptContactRequestAsync(Guid id, CancellationToken cancellationToken);

    /// <summary><c>POST /api/my/contact-requests/{id}/decline</c> (FEAT-011, author only); success is 200.</summary>
    Task<MainResult<ContactAnswerWire>> DeclineContactRequestAsync(Guid id, CancellationToken cancellationToken);

    /// <summary><c>POST /api/my/contact-requests/{id}/withdraw</c> (FEAT-011, requester only); success is 200.</summary>
    Task<MainResult<ContactAnswerWire>> WithdrawContactRequestAsync(Guid id, CancellationToken cancellationToken);
    /// <summary><c>GET /api/listings/{id}/chip-matches</c>: the chip matches of the caller's own listing (the redirect page); needs a signed-in person.</summary>
    Task<MainResult<ChipMatchesWire>> GetChipMatchesAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// <c>GET /api/listings/{id}/matches?tier={tier}</c>: chip matches first, then the analysis state and the AI suggestions of the tiers 0 to
    /// <paramref name="tier"/> (FEAT-022; 0 is the default list); needs a signed-in person. A tier outside Main's range answers 400 with the field error <c>tier</c>.
    /// </summary>
    Task<MainResult<ListingMatchesWire>> GetMatchesAsync(Guid id, int tier, CancellationToken cancellationToken);

    /// <summary><c>POST /api/listings/{id}/matches/{counterpartId}/dismissal</c>: "not the same animal"; success is 204.</summary>
    Task<MainResult<bool>> DismissMatchAsync(Guid id, Guid counterpartId, CancellationToken cancellationToken);

    /// <summary>
    /// <c>POST /api/listings/{id}/matches/{counterpartId}/confirmation</c> (FEAT-029): "this is my pet" with the consent and its version; success is 201 (a request was sent) or 200
    /// (<c>AlreadyConfirmed</c>, nothing was sent).
    /// </summary>
    Task<MainResult<MatchConfirmationWire>> ConfirmMatchAsync(Guid id, Guid counterpartId, bool consent, int consentVersion, CancellationToken cancellationToken);

    /// <summary><c>DELETE /api/listings/{id}/matches/{counterpartId}/dismissal</c>: puts the counterpart back; success is 204.</summary>
    Task<MainResult<bool>> UndoDismissalAsync(Guid id, Guid counterpartId, CancellationToken cancellationToken);

    /// <summary><c>GET /api/moderation/listings/{id}/matches</c>: the matches of any listing as staff see them (a Moderator or Admin).</summary>
    Task<MainResult<ListingMatchesWire>> GetStaffMatchesAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// The background probe of a cold start (FEAT-019): one anonymous call for the newest listing, bounded by the token of the caller only. Never
    /// consults the cold-start gate. Used by <see cref="ColdStartWaker"/> and nothing else.
    /// </summary>
    Task<WakeOutcome> WakeAsync(CancellationToken cancellationToken);

    /// <summary><c>GET /api/listings/{id}/photos/{photoId}?size=</c>: the answer is streamed; dispose it when the response has been written.</summary>
    Task<MainPhotoResult> GetPhotoAsync(Guid listingId, Guid photoId, string size, CancellationToken cancellationToken);
}

/// <summary>
/// The answer to a photo request: the status, the three headers the proxy may pass on and the open stream. It owns the response and
/// releases it when disposed. Anything else of the answer (Set-Cookie, ETag, Server, CSP, ...) is deliberately not exposed.
/// </summary>
internal sealed class MainPhotoResult : IDisposable
{
    private readonly HttpResponseMessage? _response;

    private MainPhotoResult(int? statusCode, string? contentType, long? contentLength, string? cacheControl, Stream? content, TimeSpan? retryAfter, MainUnavailableReason? unavailable, HttpResponseMessage? response)
    {
        StatusCode = statusCode;
        ContentType = contentType;
        ContentLength = contentLength;
        CacheControl = cacheControl;
        Content = content;
        RetryAfter = retryAfter;
        Unavailable = unavailable;
        _response = response;
    }

    /// <summary>The HTTP status, or <see langword="null"/> when Main did not answer.</summary>
    public int? StatusCode { get; }

    /// <summary>The media type of the body, without parameters.</summary>
    public string? ContentType { get; }

    public long? ContentLength { get; }

    /// <summary>The cache header of Main, passed on as it is.</summary>
    public string? CacheControl { get; }

    /// <summary>The body of a 200.</summary>
    public Stream? Content { get; }

    public TimeSpan? RetryAfter { get; }

    /// <summary>Set when Main gave no usable answer.</summary>
    public MainUnavailableReason? Unavailable { get; }

    public bool IsSuccess => StatusCode == 200 && Content is not null;

    public static MainPhotoResult Success(HttpResponseMessage response, Stream content, string? contentType, long? contentLength, string? cacheControl) =>
        new(200, contentType, contentLength, cacheControl, content, null, null, response);

    public static MainPhotoResult Failed(int statusCode, TimeSpan? retryAfter = null) =>
        new(statusCode, null, null, null, null, retryAfter, null, null);

    public static MainPhotoResult NoAnswer(MainUnavailableReason reason) =>
        new(null, null, null, null, null, null, reason, null);

    public void Dispose()
    {
        Content?.Dispose();
        _response?.Dispose();
    }
}
