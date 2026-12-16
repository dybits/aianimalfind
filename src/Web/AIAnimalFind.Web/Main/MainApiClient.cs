using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Hosting.ColdStart;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Main;

/// <summary>
/// The typed <see cref="HttpClient"/> for Main (ADR-0014). It never retries, with one exception (ADR-0031, FEAT-019): a write that the
/// gateway answered "not forwarded" (503 <c>upstream-unavailable</c> or <c>auth-keys-unavailable</c>) or whose connection was refused is sent once
/// more, because nothing reached Main (an upload repeated after a timeout would publish twice). Page reads on a cold path wait only a few seconds and
/// hand over to a background probe (<see cref="ColdStartWaker"/>); a publish waits for the cold start within the overall budget of the request.
/// It never follows redirects, sends no cookies, sends the Bearer token only for a signed-in person, forwards the browser address as
/// <c>X-Forwarded-For</c> (through <see cref="ClientIpForwardingHandler"/>), caps JSON answers at 256 KB and answers with a
/// <see cref="MainResult{T}"/> that holds no response text.
/// </summary>
internal sealed partial class MainApiClient(
    HttpClient http,
    IOptions<MainApiOptions> options,
    ISessionAccessToken tokens,
    ILogger<MainApiClient> logger,
    ColdStartContext? cold = null) : IMainApiClient
{
    internal const string WakeOperation = "wake-probe";

    private enum ColdMode
    {
        /// <summary>One attempt with the per-call timeout, as before.</summary>
        None,

        /// <summary>A page read: short budget on a path that may be cold, then "waking up" and the background probe.</summary>
        Read,

        /// <summary>A write: waits within the overall budget of the request and repeats once when nothing was forwarded.</summary>
        Write,
    }

    /// <summary>The largest JSON answer read.</summary>
    internal const long MaxResponseBytes = 256 * 1024;

    internal const string CreateOperation = "create-listing";
    internal const string GetListingOperation = "get-listing";
    internal const string MyListingsOperation = "my-listings";
    internal const string AccountListingsOperation = "account-listings";
    internal const string AccountRequestsOperation = "account-contact-requests";
    internal const string AccountPreferencesOperation = "account-email-preferences";
    internal const string SearchOperation = "search-listings";
    internal const string RecentOperation = "recent-listings";
    internal const string NearbyOperation = "nearby-listings";
    internal const string PhotoOperation = "get-photo";
    internal const string EditOperation = "edit-listing";
    internal const string CloseOperation = "close-listing";
    internal const string ReopenOperation = "reopen-listing";
    internal const string DeleteOperation = "delete-listing";
    internal const string ReportOperation = "report-listing";
    internal const string QueueOperation = "moderation-queue";
    internal const string MatchFeedbackOperation = "match-feedback-weekly";
    internal const string StaffListingOperation = "staff-listing";
    internal const string RemoveOperation = "remove-listing";
    internal const string RestoreOperation = "restore-listing";
    internal const string DismissOperation = "dismiss-reports";
    internal const string EligibilityOperation = "contact-eligibility";
    internal const string SendContactOperation = "send-contact-request";
    internal const string ContactListOperation = "list-contact-requests";
    internal const string ContactSummaryOperation = "contact-summary";
    internal const string ContactDetailOperation = "get-contact-request";
    internal const string AcceptContactOperation = "accept-contact-request";
    internal const string DeclineContactOperation = "decline-contact-request";
    internal const string WithdrawContactOperation = "withdraw-contact-request";
    internal const string GetEmailPreferencesOperation = "get-email-preferences";
    internal const string ConfirmMatchOperation = "confirm-match";
    internal const string SetEmailPreferencesOperation = "set-email-preferences";

    /// <summary>The largest JSON answer read from the contact request endpoints (they return a few small cards).</summary>
    internal const long MaxContactResponseBytes = 64 * 1024;
    internal const string ChipMatchesOperation = "chip-matches";
    internal const string MatchesOperation = "listing-matches";
    internal const string DismissMatchOperation = "dismiss-match";
    internal const string UndoDismissalOperation = "undo-dismissal";
    internal const string StaffMatchesOperation = "staff-matches";

    /// <summary>The prefix of the problem types of Main; the rest is the stable code.</summary>
    internal const string ProblemTypePrefix = ProblemCodes.Prefix;

    private const int MaxFieldErrors = 20;
    private const int MaxTraceIdLength = 64;
    private const string PhotosField = "photos";

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]*(\[\d{1,2}\])?$")]
    private static partial Regex FieldName();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9\-]*(\.[A-Za-z0-9\-]+)+$")]
    private static partial Regex ErrorCode();

    /// <summary>Configures the <see cref="HttpClient"/> (DI registration and tests): base address, no overall timeout, the JSON size cap.</summary>
    internal static void Configure(HttpClient client, MainApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        client.BaseAddress = new Uri(options.BaseUrl!, UriKind.Absolute);
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.MaxResponseContentBufferSize = MaxResponseBytes;
    }

    public async Task<MainResult<ListingDetailsWire>> CreateListingAsync(NewListingRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var message = new HttpRequestMessage(HttpMethod.Post, "api/listings") { Content = BuildMultipart(request) };
        return await SendAsync<ListingDetailsWire>(
            message,
            CreateOperation,
            options.Value.UploadTimeout,
            HttpStatusCode.Created,
            requireToken: true,
            cancellationToken,
            mode: ColdMode.Write,
            factory: () => new HttpRequestMessage(HttpMethod.Post, "api/listings") { Content = BuildMultipart(request) });
    }

    public async Task<MainResult<ListingDetailsWire>> EditListingAsync(EditListingRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var message = new HttpRequestMessage(HttpMethod.Put, $"api/listings/{request.ListingId:D}") { Content = BuildMultipart(new NewListingRequest(request.Fields, request.Photos), request.RemovePhotoIds) };
        return await SendAsync<ListingDetailsWire>(message, EditOperation, options.Value.UploadTimeout, HttpStatusCode.OK, requireToken: true, cancellationToken);
    }

    public async Task<MainResult<ListingDetailsWire>> CloseListingAsync(Guid id, string reason, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);

        var message = new HttpRequestMessage(HttpMethod.Post, $"api/listings/{id:D}/close") { Content = JsonContent.Create(new { reason }, options: _json) };
        return await SendAsync<ListingDetailsWire>(message, CloseOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken);
    }

    public async Task<MainResult<ListingDetailsWire>> ReopenListingAsync(Guid id, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, $"api/listings/{id:D}/reopen");
        return await SendAsync<ListingDetailsWire>(message, ReopenOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken);
    }

    public async Task<MainResult<bool>> DeleteListingAsync(Guid id, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Delete, $"api/listings/{id:D}");
        return await SendAsync<bool>(message, DeleteOperation, options.Value.Timeout, HttpStatusCode.NoContent, requireToken: true, cancellationToken);
    }

    public async Task<MainResult<ReportedWire>> ReportListingAsync(Guid id, string reason, string? comment, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);

        var message = new HttpRequestMessage(HttpMethod.Post, $"api/listings/{id:D}/reports") { Content = JsonContent.Create(new { reason, comment }, options: _json) };
        return await SendAsync<ReportedWire>(message, ReportOperation, options.Value.Timeout, HttpStatusCode.Created, requireToken: true, cancellationToken);
    }

    public async Task<MainResult<ModerationQueueWire>> GetModerationQueueAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, $"api/moderation/reports?page={page}&pageSize={pageSize}");
        return await SendAsync<ModerationQueueWire>(message, QueueOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken);
    }

    public async Task<MainResult<MatchFeedbackWeeklyWire>> GetMatchFeedbackWeeklyAsync(CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, "api/moderation/match-feedback/weekly");
        return await SendAsync<MatchFeedbackWeeklyWire>(message, MatchFeedbackOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken);
    }

    public async Task<MainResult<StaffListingWire>> GetStaffListingAsync(Guid id, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, $"api/moderation/listings/{id:D}");
        return await SendAsync<StaffListingWire>(message, StaffListingOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken);
    }

    public Task<MainResult<StaffListingWire>> RemoveListingAsync(Guid id, string reason, CancellationToken cancellationToken) =>
        ModerateAsync(id, "remove", RemoveOperation, reason, cancellationToken);

    public Task<MainResult<StaffListingWire>> RestoreListingAsync(Guid id, string reason, CancellationToken cancellationToken) =>
        ModerateAsync(id, "restore", RestoreOperation, reason, cancellationToken);

    public Task<MainResult<StaffListingWire>> DismissReportsAsync(Guid id, string reason, CancellationToken cancellationToken) =>
        ModerateAsync(id, "dismiss-reports", DismissOperation, reason, cancellationToken);

    private async Task<MainResult<StaffListingWire>> ModerateAsync(Guid id, string action, string operation, string reason, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);

        var message = new HttpRequestMessage(HttpMethod.Post, $"api/moderation/listings/{id:D}/{action}") { Content = JsonContent.Create(new { reason }, options: _json) };
        return await SendAsync<StaffListingWire>(message, operation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken);
    }

    public async Task<MainResult<ListingDetailsWire>> GetListingAsync(Guid id, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, $"api/listings/{id:D}");
        return await SendAsync<ListingDetailsWire>(message, GetListingOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: false, cancellationToken, mode: ColdMode.Read);
    }

    public async Task<MainResult<ListingPageWire>> SearchListingsAsync(SearchListingsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var message = new HttpRequestMessage(HttpMethod.Get, "api/listings?" + request.ToQueryString());
        return await SendAsync<ListingPageWire>(message, SearchOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: false, cancellationToken, mode: ColdMode.Read);
    }

    public async Task<MainResult<ListingPageWire>> SearchListingsAnonymousAsync(SearchListingsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var message = new HttpRequestMessage(HttpMethod.Get, "api/listings?" + request.ToQueryString());
        return await SendAsync<ListingPageWire>(message, RecentOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: false, cancellationToken, anonymous: true, mode: ColdMode.Read);
    }

    public async Task<MainResult<ListingPageWire>> SearchNearbyAsync(SearchListingsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var message = new HttpRequestMessage(HttpMethod.Get, "api/listings?" + request.ToQueryString());
        return await SendAsync<ListingPageWire>(message, NearbyOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: false, cancellationToken, anonymous: true, mode: ColdMode.Read);
    }

    public async Task<WakeOutcome> WakeAsync(CancellationToken cancellationToken)
    {
        // One anonymous attempt, bounded only by the caller (the waker): never consults the gate, so it cannot call itself.
        using var message = new HttpRequestMessage(HttpMethod.Get, "api/listings?" + new SearchListingsRequest(Sort: "newest", Page: 1, PageSize: 1).ToQueryString());
        var (result, _) = await AttemptAsync<ListingPageWire>(message, WakeOperation, HttpStatusCode.OK, requireToken: false, MaxResponseBytes, anonymous: true, cancellationToken, cancellationToken);
        if (result.IsSuccess)
        {
            return WakeOutcome.Ready;
        }

        return Classify(result.Failure) == FailureClass.Real ? WakeOutcome.Failed : WakeOutcome.Transient;
    }

    public async Task<MainResult<MyListingsWire>> GetMyListingsAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, $"api/my/listings?page={page}&pageSize={pageSize}");
        return await SendAsync<MyListingsWire>(message, MyListingsOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken);
    }

    public async Task<MainResult<MyListingsWire>> GetMyListingsForAccountAsync(CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, "api/my/listings?page=1&pageSize=50");
        return await SendAsync<MyListingsWire>(message, AccountListingsOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken, mode: ColdMode.Read);
    }

    public async Task<MainResult<ContactEligibilityWire>> GetContactEligibilityAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, $"api/listings/{listingId:D}/contact-eligibility");
        return await SendAsync<ContactEligibilityWire>(message, EligibilityOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken, MaxContactResponseBytes);
    }

    public async Task<MainResult<ContactRequestCreatedWire>> CreateContactRequestAsync(CreateContactRequestWire request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var message = new HttpRequestMessage(HttpMethod.Post, "api/contact-requests") { Content = JsonContent.Create(request, options: _json) };
        return await SendAsync<ContactRequestCreatedWire>(message, SendContactOperation, options.Value.Timeout, HttpStatusCode.Created, requireToken: true, cancellationToken, MaxContactResponseBytes);
    }

    public async Task<MainResult<ContactRequestPageWire>> GetContactRequestsAsync(string box, int page, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(box);

        var message = new HttpRequestMessage(HttpMethod.Get, $"api/my/contact-requests?box={Uri.EscapeDataString(box)}&page={page}");
        return await SendAsync<ContactRequestPageWire>(message, ContactListOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken, MaxContactResponseBytes);
    }

    public async Task<MainResult<ContactRequestPageWire>> GetReceivedRequestsForAccountAsync(CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, "api/my/contact-requests?box=received&page=1");
        return await SendAsync<ContactRequestPageWire>(message, AccountRequestsOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken, MaxContactResponseBytes, mode: ColdMode.Read);
    }

    public async Task<MainResult<EmailPreferencesWire>> GetEmailPreferencesForAccountAsync(CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, "api/my/email-preferences");
        return await SendAsync<EmailPreferencesWire>(message, AccountPreferencesOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken, MaxContactResponseBytes, mode: ColdMode.Read);
    }

    public async Task<MainResult<EmailPreferencesWire>> GetEmailPreferencesAsync(CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, "api/my/email-preferences");
        return await SendAsync<EmailPreferencesWire>(message, GetEmailPreferencesOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken, MaxContactResponseBytes);
    }

    public async Task<MainResult<EmailPreferencesWire>> SetEmailPreferencesAsync(bool aiMatchEmails, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Put, "api/my/email-preferences") { Content = JsonContent.Create(new { aiMatchEmails }, options: _json) };
        return await SendAsync<EmailPreferencesWire>(message, SetEmailPreferencesOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken, MaxContactResponseBytes);
    }

    public async Task<MainResult<ContactSummaryWire>> GetContactSummaryAsync(CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, "api/my/contact-requests/summary");
        return await SendAsync<ContactSummaryWire>(message, ContactSummaryOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken, MaxContactResponseBytes, mode: ColdMode.Read);
    }

    public async Task<MainResult<ContactRequestDetailWire>> GetContactRequestAsync(Guid id, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, $"api/my/contact-requests/{id:D}");
        return await SendAsync<ContactRequestDetailWire>(message, ContactDetailOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken, MaxContactResponseBytes);
    }

    public Task<MainResult<ContactAnswerWire>> AcceptContactRequestAsync(Guid id, CancellationToken cancellationToken) =>
        AnswerContactAsync(id, "accept", AcceptContactOperation, cancellationToken);

    public Task<MainResult<ContactAnswerWire>> DeclineContactRequestAsync(Guid id, CancellationToken cancellationToken) =>
        AnswerContactAsync(id, "decline", DeclineContactOperation, cancellationToken);

    public Task<MainResult<ContactAnswerWire>> WithdrawContactRequestAsync(Guid id, CancellationToken cancellationToken) =>
        AnswerContactAsync(id, "withdraw", WithdrawContactOperation, cancellationToken);

    private async Task<MainResult<ContactAnswerWire>> AnswerContactAsync(Guid id, string action, string operation, CancellationToken cancellationToken)
    {
        // The body is an empty JSON object: the answer is the route, the person is the token.
        var message = new HttpRequestMessage(HttpMethod.Post, $"api/my/contact-requests/{id:D}/{action}") { Content = JsonContent.Create(new { }, options: _json) };
        return await SendAsync<ContactAnswerWire>(message, operation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken, MaxContactResponseBytes);
    }

    public async Task<MainResult<ChipMatchesWire>> GetChipMatchesAsync(Guid id, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, $"api/listings/{id:D}/chip-matches");
        return await SendAsync<ChipMatchesWire>(message, ChipMatchesOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken);
    }

    public async Task<MainResult<ListingMatchesWire>> GetMatchesAsync(Guid id, int tier, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, string.Create(CultureInfo.InvariantCulture, $"api/listings/{id:D}/matches?tier={tier}"));
        return await SendAsync<ListingMatchesWire>(message, MatchesOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken);
    }

    public async Task<MainResult<bool>> DismissMatchAsync(Guid id, Guid counterpartId, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, $"api/listings/{id:D}/matches/{counterpartId:D}/dismissal");
        return await SendAsync<bool>(message, DismissMatchOperation, options.Value.Timeout, HttpStatusCode.NoContent, requireToken: true, cancellationToken);
    }

    public async Task<MainResult<MatchConfirmationWire>> ConfirmMatchAsync(Guid id, Guid counterpartId, bool consent, int consentVersion, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, $"api/listings/{id:D}/matches/{counterpartId:D}/confirmation")
        {
            Content = JsonContent.Create(new ConfirmMatchWire(consent, consentVersion), options: _json),
        };

        // A new request answers 201, a repeat 200 (see HandleAsync).
        return await SendAsync<MatchConfirmationWire>(message, ConfirmMatchOperation, options.Value.Timeout, HttpStatusCode.Created, requireToken: true, cancellationToken, MaxContactResponseBytes);
    }

    public async Task<MainResult<bool>> UndoDismissalAsync(Guid id, Guid counterpartId, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Delete, $"api/listings/{id:D}/matches/{counterpartId:D}/dismissal");
        return await SendAsync<bool>(message, UndoDismissalOperation, options.Value.Timeout, HttpStatusCode.NoContent, requireToken: true, cancellationToken);
    }

    public async Task<MainResult<ListingMatchesWire>> GetStaffMatchesAsync(Guid id, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, $"api/moderation/listings/{id:D}/matches");
        return await SendAsync<ListingMatchesWire>(message, StaffMatchesOperation, options.Value.Timeout, HttpStatusCode.OK, requireToken: true, cancellationToken);
    }

    public async Task<MainPhotoResult> GetPhotoAsync(Guid listingId, Guid photoId, string size, CancellationToken cancellationToken)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, $"api/listings/{listingId:D}/photos/{photoId:D}?size={Uri.EscapeDataString(size)}");
        var token = await tokens.GetAsync(cancellationToken);
        if (token is not null)
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        // The timeout covers the headers; the body is streamed to the browser afterwards and ends with the request.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Value.Timeout);

        HttpResponseMessage? response = null;
        try
        {
            response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var status = (int)response.StatusCode;
            if (response.StatusCode != HttpStatusCode.OK)
            {
                var retryAfter = ReadRetryAfter(response);
                response.Dispose();
                response = null;
                return status >= 500
                    ? PhotoUnavailable(MainUnavailableReason.ServerError, status, null)
                    : MainPhotoResult.Failed(status, retryAfter);
            }

            var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var result = MainPhotoResult.Success(
                response,
                stream,
                response.Content.Headers.ContentType?.MediaType,
                response.Content.Headers.ContentLength,
                response.Headers.CacheControl?.ToString());
            response = null;
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return PhotoUnavailable(MainUnavailableReason.Timeout, null, nameof(TimeoutException));
        }
        catch (HttpRequestException exception)
        {
            return PhotoUnavailable(MainUnavailableReason.ConnectionFailed, null, exception.GetType().Name);
        }
        finally
        {
            response?.Dispose();
            message.Dispose();
        }
    }

    private static MultipartFormDataContent BuildMultipart(NewListingRequest request, IReadOnlyList<Guid>? removePhotoIds = null)
    {
        var content = new MultipartFormDataContent();
        foreach (var (name, value) in request.Fields)
        {
            content.Add(new StringContent(value), name);
        }

        foreach (var photoId in removePhotoIds ?? [])
        {
            content.Add(new StringContent(photoId.ToString("D")), "removePhotoIds");
        }

        for (var index = 0; index < request.Photos.Count; index++)
        {
            var file = new StreamContent(request.Photos[index].Open());
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            // The original file name is never sent: Main ignores it and it may carry personal information.
            content.Add(file, PhotosField, $"photo-{index + 1}");
        }

        return content;
    }

    private async Task<MainResult<T>> SendAsync<T>(
        HttpRequestMessage request,
        string operation,
        TimeSpan timeout,
        HttpStatusCode successStatus,
        bool requireToken,
        CancellationToken cancellationToken,
        long maxResponseBytes = MaxResponseBytes,
        bool anonymous = false,
        ColdMode mode = ColdMode.None,
        Func<HttpRequestMessage>? factory = null)
    {
        if (cold is null || mode == ColdMode.None)
        {
            using (request)
            {
                using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutSource.CancelAfter(timeout);
                return (await AttemptAsync<T>(request, operation, successStatus, requireToken, maxResponseBytes, anonymous, timeoutSource.Token, cancellationToken)).Result;
            }
        }

        return mode == ColdMode.Read
            ? await ReadAsync<T>(request, operation, timeout, successStatus, requireToken, maxResponseBytes, anonymous, cancellationToken)
            : await WriteAsync<T>(request, factory!, operation, successStatus, requireToken, maxResponseBytes, anonymous, cancellationToken);
    }

    /// <summary>A page read (ADR-0031): on a path that may be cold it waits only <c>NoticeAfter</c>, then the page says "waking up" and one background probe waits for the backend.</summary>
    private async Task<MainResult<T>> ReadAsync<T>(
        HttpRequestMessage request,
        string operation,
        TimeSpan timeout,
        HttpStatusCode successStatus,
        bool requireToken,
        long maxResponseBytes,
        bool anonymous,
        CancellationToken cancellationToken)
    {
        using (request)
        {
            var state = cold!.Gate.Current;
            if (state == ColdStartState.Failed)
            {
                // The probe gave up a moment ago: no call, the page says "temporarily unavailable".
                return MainResult<T>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout));
            }

            if (state == ColdStartState.Waking)
            {
                return MainResult<T>.Failed(MainFailure.Unavailable(MainUnavailableReason.Waking));
            }

            var warm = state == ColdStartState.Ready;
            using var budget = TimedToken.Create(cold.Time, warm ? timeout : cold.Options.NoticeAfter, cancellationToken);
            var (result, _) = await AttemptAsync<T>(request, operation, successStatus, requireToken, maxResponseBytes, anonymous, budget.Token, cancellationToken);
            if (result.IsSuccess)
            {
                cold.Gate.MarkReady();
                return result;
            }

            if (Classify(result.Failure) == FailureClass.Real)
            {
                return result;
            }

            if (!warm)
            {
                cold.Waker.EnsureStarted();
                return MainResult<T>.Failed(MainFailure.Unavailable(MainUnavailableReason.Waking, result.Failure.StatusCode, result.Failure.TraceId));
            }

            cold.Gate.MarkSuspect();
            return result;
        }
    }

    /// <summary>
    /// A write (ADR-0031): one attempt within what is left of the overall budget of the request. Only a request the gateway did not forward, or a
    /// refused connection, is sent once more (the request is rebuilt, so the photo streams are opened again); a timeout or any other failure is not.
    /// </summary>
    private async Task<MainResult<T>> WriteAsync<T>(
        HttpRequestMessage first,
        Func<HttpRequestMessage> factory,
        string operation,
        HttpStatusCode successStatus,
        bool requireToken,
        long maxResponseBytes,
        bool anonymous,
        CancellationToken cancellationToken)
    {
        var current = first;
        for (var attempt = 0; ; attempt++)
        {
            MainResult<T> result;
            bool refused;
            try
            {
                using var budget = cold!.Deadline.CreateToken(cancellationToken);
                (result, refused) = await AttemptAsync<T>(current, operation, successStatus, requireToken, maxResponseBytes, anonymous, budget.Token, cancellationToken);
            }
            finally
            {
                current.Dispose();
            }

            if (result.IsSuccess)
            {
                cold.Gate.MarkReady();
                return result;
            }

            var failure = result.Failure;
            var failureClass = Classify(failure);
            if (failureClass == FailureClass.Real)
            {
                return result;
            }

            var remaining = cold.Deadline.Remaining;
            if (attempt == 0 && TransientFailure.IsSafeToRepeat(failureClass, refused) && remaining > TimeSpan.Zero)
            {
                var wait = Min(failure.RetryAfter ?? cold.Options.RetryDelay, TimeSpan.FromSeconds(5), remaining);
                ColdStartLog.WriteRepeated(logger, operation, failureClass == FailureClass.NotForwarded ? "not-forwarded" : "connection-refused");
                await Task.Delay(wait, cold.Time, cancellationToken);
                current = factory();
                continue;
            }

            // Not repeated: a gateway answer that stayed "not forwarded" is reported as an outage, like every other 5xx.
            return failure.IsUnavailable ? result : Failed<T>(operation, MainUnavailableReason.ServerError, failure.StatusCode, failure.TraceId, null);
        }
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b, TimeSpan c) => TimeSpan.FromTicks(Math.Min(a.Ticks, Math.Min(b.Ticks, c.Ticks)));

    private static FailureClass Classify(MainFailure failure) =>
        TransientFailure.Classify(
            failure.StatusCode,
            failure.Code,
            failure.Reason == MainUnavailableReason.Timeout,
            failure.Reason == MainUnavailableReason.ConnectionFailed);

    /// <summary>One attempt. <paramref name="bounded"/> carries the time limit; only the caller token decides whether a cancellation is the caller leaving.</summary>
    private async Task<(MainResult<T> Result, bool Refused)> AttemptAsync<T>(
        HttpRequestMessage request,
        string operation,
        HttpStatusCode successStatus,
        bool requireToken,
        long maxResponseBytes,
        bool anonymous,
        CancellationToken bounded,
        CancellationToken cancellationToken)
    {
        var time = cold?.Time ?? TimeProvider.System;
        var started = time.GetTimestamp();

        // An anonymous call never reads the token of the viewer: its answer is shared, so it must not depend on who asked.
        var token = anonymous ? null : await tokens.GetAsync(cancellationToken);
        if (token is null && requireToken)
        {
            // Nobody is signed in: there is nothing to send and Main would answer 401. The caller handles it like any other 401.
            return (MainResult<T>.Failed(new MainFailure(StatusCodes.Status401Unauthorized, null, MainFailure.NoFieldErrors, null, null, null)), false);
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        try
        {
            using var response = await http.SendAsync(request, bounded);
            return (await HandleAsync<T>(response, operation, successStatus, maxResponseBytes, bounded), false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Not the caller: the time limit elapsed.
            return (Failed<T>(operation, MainUnavailableReason.Timeout, null, null, nameof(TimeoutException), ElapsedMs(time, started)), false);
        }
        catch (HttpRequestException exception)
        {
            var refused = exception.HttpRequestError == HttpRequestError.ConnectionError;
            return (Failed<T>(operation, MainUnavailableReason.ConnectionFailed, null, null, exception.GetType().Name, ElapsedMs(time, started)), refused);
        }
    }

    private static long ElapsedMs(TimeProvider time, long started) => (long)time.GetElapsedTime(started).TotalMilliseconds;

    private async Task<MainResult<T>> HandleAsync<T>(HttpResponseMessage response, string operation, HttpStatusCode successStatus, long maxResponseBytes, CancellationToken cancellationToken)
    {
        var status = (int)response.StatusCode;

        // A match confirmation answers 201 when a request was sent and 200 for a repeat; both carry the same body.
        if (response.StatusCode == successStatus || (operation == ConfirmMatchOperation && response.StatusCode == HttpStatusCode.OK))
        {
            if (successStatus == HttpStatusCode.NoContent)
            {
                // Nothing to read: the status is the answer.
                return MainResult<T>.Success(default!);
            }

            try
            {
                // HttpClient has buffered the answer already (at most the client-wide 256 KB), so its length is known: a smaller cap is checked here.
                if (response.Content.Headers.ContentLength is { } length && length > maxResponseBytes)
                {
                    return Failed<T>(operation, MainUnavailableReason.ConnectionFailed, status, null, null);
                }

                var value = await response.Content.ReadFromJsonAsync<T>(_json, cancellationToken);
                if (value is not null)
                {
                    return MainResult<T>.Success(value);
                }
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
            {
                return Failed<T>(operation, MainUnavailableReason.InvalidResponse, status, null, exception.GetType().Name);
            }

            return Failed<T>(operation, MainUnavailableReason.InvalidResponse, status, null, null);
        }

        var problem = await ReadProblemAsync(response, cancellationToken);
        var retryAfter = status is StatusCodes.Status429TooManyRequests or StatusCodes.Status503ServiceUnavailable ? ReadRetryAfter(response) : null;

        // A 5xx without one of Main's stable codes is an outage; a 503 with a stable code is an ordinary, named failure.
        if (status >= 500 && !(status == StatusCodes.Status503ServiceUnavailable && problem.Code is not null))
        {
            return Failed<T>(operation, MainUnavailableReason.ServerError, status, problem.TraceId, null);
        }

        if (!IsExpectedFailure(status))
        {
            WebLog.MainCallFailed(logger, operation, status, "unexpected-status", null, problem.TraceId);
        }

        return MainResult<T>.Failed(new MainFailure(status, problem.Code, problem.FieldErrors, retryAfter, problem.TraceId, null, problem.AvailableAgainAt, problem.RequestId));
    }

    private static bool IsExpectedFailure(int status) =>
        status is StatusCodes.Status400BadRequest
            or StatusCodes.Status401Unauthorized
            or StatusCodes.Status403Forbidden
            or StatusCodes.Status404NotFound
            or StatusCodes.Status409Conflict
            or StatusCodes.Status410Gone
            or StatusCodes.Status413PayloadTooLarge
            or StatusCodes.Status415UnsupportedMediaType
            or StatusCodes.Status429TooManyRequests
            or StatusCodes.Status503ServiceUnavailable;

    private MainResult<T> Failed<T>(string operation, MainUnavailableReason reason, int? status, string? traceId, string? exceptionType, long? elapsedMs = null)
    {
        WebLog.MainCallFailed(logger, operation, status, ReasonName(reason), exceptionType, traceId, elapsedMs);
        return MainResult<T>.Failed(MainFailure.Unavailable(reason, status, traceId));
    }

    private MainPhotoResult PhotoUnavailable(MainUnavailableReason reason, int? status, string? exceptionType)
    {
        WebLog.MainCallFailed(logger, PhotoOperation, status, ReasonName(reason), exceptionType, null);
        return MainPhotoResult.NoAnswer(reason);
    }

    private static string ReasonName(MainUnavailableReason reason) => reason switch
    {
        MainUnavailableReason.Timeout => "timeout",
        MainUnavailableReason.ConnectionFailed => "connection-failed",
        MainUnavailableReason.ServerError => "server-error",
        MainUnavailableReason.Waking => "waking",
        _ => "invalid-response",
    };

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Retry-After", out var values) ? RetryAfter.Parse(values.FirstOrDefault()) : null;

    /// <summary>
    /// Reads only the problem type (reduced to Main's stable code), the field errors (only well-formed field names and codes) and the
    /// trace id. Titles, details and anything else are never read, so none of Main's text can reach a page.
    /// </summary>
    private static async Task<(string? Code, IReadOnlyDictionary<string, string[]> FieldErrors, string? TraceId, DateTimeOffset? AvailableAgainAt, Guid? RequestId)> ReadProblemAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var wire = await response.Content.ReadFromJsonAsync<MainProblemWire>(_json, cancellationToken);
            if (wire is null)
            {
                return (null, MainFailure.NoFieldErrors, null, null, null);
            }

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var (field, codes) in wire.Errors ?? [])
            {
                if (errors.Count >= MaxFieldErrors)
                {
                    break;
                }

                var valid = (codes ?? []).Where(code => code is not null && code.Length <= 64 && ErrorCode().IsMatch(code)).ToArray();
                if (valid.Length > 0 && field.Length <= 40 && FieldName().IsMatch(field))
                {
                    errors[field] = valid;
                }
            }

            return (CodeOf(wire.Type), errors, SafeTraceId(wire.TraceId), ParseTime(wire.AvailableAgainAt), ParseId(wire.RequestId));
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
        {
            return (null, MainFailure.NoFieldErrors, null, null, null);
        }
    }

    /// <summary>Reads the id of the request a refused match confirmation points at; anything that is not a GUID is ignored.</summary>
    private static Guid? ParseId(JsonElement? value) =>
        value is { ValueKind: JsonValueKind.String } element && Guid.TryParse(element.GetString(), out var id) && id != Guid.Empty ? id : null;

    /// <summary>Reads the "try again at" time of a refused contact request; anything that is not a date and time is ignored.</summary>
    private static DateTimeOffset? ParseTime(JsonElement? value) =>
        value is { ValueKind: JsonValueKind.String } element
        && element.GetString() is { Length: <= 40 } text
        && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : null;

    /// <summary>The stable code in a problem type of Main, or <see langword="null"/> for anything else (an RFC link, a foreign type).</summary>
    internal static string? CodeOf(string? type) => ProblemCodes.CodeOf(type);

    /// <summary>Keeps a trace id only when it is short and made of identifier characters, so it is safe to log.</summary>
    private static string? SafeTraceId(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= MaxTraceIdLength && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or ':' or '.')
            ? value
            : null;
}
