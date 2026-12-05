using System.Diagnostics.Metrics;

namespace Main.Application.Observability;

/// <summary>
/// The metrics of the Main service (meter <c>AIAnimalFind.Main</c>, design section 8). Tags carry codes only (a listing type, a
/// rejection reason, a policy name), never an id, an email or a coordinate.
/// </summary>
public sealed class MainMetrics
{
    /// <summary>The meter name.</summary>
    public const string MeterName = "AIAnimalFind.Main";

    private readonly Counter<long> _listingsCreated;
    private readonly Counter<long> _photosRejected;
    private readonly Histogram<double> _photoProcessingDuration;
    private readonly Counter<long> _rateLimitRejected;
    private readonly Histogram<double> _searchDuration;
    private readonly Counter<long> _moderationActions;
    private readonly Counter<long> _reportsFiled;
    private readonly Counter<long> _usersErased;
    private readonly Counter<long> _emailsSent;
    private readonly Counter<long> _emailsFailed;
    private readonly Counter<long> _emailsThrottled;
    private readonly Counter<long> _emailsDropped;
    private readonly Counter<long> _contactRequestsCreated;
    private readonly Counter<long> _contactRequestsCancelled;
    private readonly Counter<long> _contactRequestsRefused;
    private readonly Counter<long> _contactRequestsAccepted;
    private readonly Counter<long> _contactRequestsDeclined;
    private readonly Counter<long> _contactRequestsExpired;
    private readonly Counter<long> _contactRefusedUnverified;
    private readonly Counter<long> _listingsRefusedUnverified;
    private readonly Counter<long> _listingsPurged;
    private readonly Counter<long> _listingsPurgeFailed;
    private readonly Counter<long> _purgeTombstones;
    private readonly Counter<long> _retentionWarnings;
    private readonly Counter<long> _retentionNotices;
    private readonly Counter<long> _retentionDeleted;
    private int _retentionDue;
    private long _retentionOverdueSeconds;
    private int _purgePending;
    private long _purgeOldestAgeSeconds;
    private int _photoFoldersPending;
    private int _emailsPending;
    private long _emailOldestAgeSeconds;
    private readonly Counter<long> _aiTextSent;
    private readonly Counter<long> _aiTextEmpty;
    private readonly Counter<long> _aiTextRemoved;
    private readonly Counter<long> _chipLookups;
    private readonly Counter<long> _chipFanOutListings;
    private readonly Counter<long> _chipHoldsPublished;
    private readonly Counter<long> _erasureTombstones;
    private readonly Counter<long> _erasureUnreadable;
    private readonly Counter<long> _matchesRequests;
    private readonly Counter<long> _matchDismissals;
    private readonly Counter<long> _matchConfirmations;
    private readonly Counter<long> _matchConfirmRefused;
    private readonly Counter<long> _matchNotices;
    private readonly Counter<long> _matchResultsScan;
    private int _matchNoticesPending;
    private long _matchNoticeOldestAgeMinutes;

    public MainMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        var meter = meterFactory.Create(MeterName);
        _listingsCreated = meter.CreateCounter<long>("main.listings.created", unit: "{listing}", description: "Listings created, by type.");
        _photosRejected = meter.CreateCounter<long>("main.photos.rejected", unit: "{photo}", description: "Photos rejected, by reason code.");
        _photoProcessingDuration = meter.CreateHistogram<double>("main.photos.processing.duration", unit: "ms", description: "Time to validate and re-encode one photo.");
        _rateLimitRejected = meter.CreateCounter<long>("main.ratelimit.rejected", unit: "{request}", description: "Requests answered 429, by policy.");
        _searchDuration = meter.CreateHistogram<double>("main.search.duration", unit: "ms", description: "Time to validate and answer one listing search.");
        _moderationActions = meter.CreateCounter<long>("main.moderation.actions", unit: "{action}", description: "Moderator actions, by action.");
        _reportsFiled = meter.CreateCounter<long>("main.reports.filed", unit: "{report}", description: "Listing reports filed.");
        _usersErased = meter.CreateCounter<long>("main.erasure.users", unit: "{user}", description: "Accounts erased in Main (FEAT-010).");
        _emailsSent = meter.CreateCounter<long>("main.emails.sent", unit: "{email}", description: "E-mails handed to the provider, by kind.");
        _emailsFailed = meter.CreateCounter<long>("main.emails.failed", unit: "{email}", description: "E-mail sends that failed, by kind and whether the failure is permanent.");
        _emailsThrottled = meter.CreateCounter<long>("main.emails.throttled", unit: "{response}", description: "Times the e-mail provider asked to slow down.");
        _emailsDropped = meter.CreateCounter<long>("main.emails.dropped", unit: "{email}", description: "E-mails dropped without sending, by reason code.");
        _contactRequestsCreated = meter.CreateCounter<long>("main.contact_requests.created", unit: "{request}", description: "Contact requests sent, by origin (listing, match).");
        _contactRequestsCancelled = meter.CreateCounter<long>("main.contact_requests.cancelled", unit: "{request}", description: "Contact requests cancelled, by cancel reason.");
        _contactRequestsRefused = meter.CreateCounter<long>("main.contact_requests.refused", unit: "{request}", description: "Contact requests refused by a rule, by problem code.");
        _contactRequestsAccepted = meter.CreateCounter<long>("main.contact_requests.accepted", unit: "{request}", description: "Contact requests accepted by their author.");
        _contactRequestsDeclined = meter.CreateCounter<long>("main.contact_requests.declined", unit: "{request}", description: "Contact requests declined by their author.");
        _contactRequestsExpired = meter.CreateCounter<long>("main.contact_requests.expired", unit: "{request}", description: "Contact requests stored as expired.");
        _contactRefusedUnverified = meter.CreateCounter<long>("main.contact.refused_unverified", unit: "{request}", description: "Contact calls refused because the caller's e-mail address is not verified, by action (create, accept).");
        _listingsRefusedUnverified = meter.CreateCounter<long>("main.listings.refused_unverified", unit: "{request}", description: "Listing creations refused because the caller's e-mail address is not verified (FEAT-028).");
        _listingsPurged = meter.CreateCounter<long>("main.listings.purged", unit: "{listing}", description: "Listings deleted for good by the purge worker, by reason label (FEAT-028).");
        _listingsPurgeFailed = meter.CreateCounter<long>("main.listings.purge_failed", unit: "{listing}", description: "Listing purges that failed and stay in the queue (FEAT-028).");
        _purgeTombstones = meter.CreateCounter<long>("main.purge.tombstones_written", unit: "{document}", description: "Purge tombstones delivered to listing-state, by result (written, stale) (FEAT-028).");
        _retentionWarnings = meter.CreateCounter<long>("main.retention.warnings_queued", unit: "{email}", description: "Retention warning e-mails queued (one per author, FEAT-028).");
        _retentionNotices = meter.CreateCounter<long>("main.retention.notices", unit: "{email}", description: "Retention warning e-mails recorded, by result (sent, failed).");
        _retentionDeleted = meter.CreateCounter<long>("main.retention.deleted", unit: "{listing}", description: "Closed listings soft-deleted by the retention rule, by path (notice, unverified).");
        meter.CreateObservableGauge(
            "main.retention.due",
            () => Volatile.Read(ref _retentionDue),
            unit: "{listing}",
            description: "Closed listings past their deletion date and not deleted yet.");
        meter.CreateObservableGauge(
            "main.retention.overdue_oldest_age",
            () => Interlocked.Read(ref _retentionOverdueSeconds),
            unit: "s",
            description: "How long the oldest Closed listing has been past its deletion date.");
        meter.CreateObservableGauge(
            "main.listings.purge_pending",
            () => Volatile.Read(ref _purgePending),
            unit: "{listing}",
            description: "Soft-deleted listings still waiting for the purge (FEAT-028).");
        meter.CreateObservableGauge(
            "main.listings.purge_oldest_age",
            () => Interlocked.Read(ref _purgeOldestAgeSeconds),
            unit: "s",
            description: "Age of the oldest soft-deleted listing still waiting for the purge; alert above 24 h (warning) and 25 days (error).");
        meter.CreateObservableGauge(
            "main.emails.pending",
            () => Volatile.Read(ref _emailsPending),
            unit: "{email}",
            description: "E-mails waiting in the outbox.");
        meter.CreateObservableGauge(
            "main.emails.oldest_age",
            () => Interlocked.Read(ref _emailOldestAgeSeconds),
            unit: "s",
            description: "Age of the oldest e-mail waiting in the outbox.");
        meter.CreateObservableGauge(
            "main.erasure.photo_folders.pending",
            () => Volatile.Read(ref _photoFoldersPending),
            unit: "{folder}",
            description: "Photo folders of erased listings still waiting for deletion.");
        _aiTextSent = meter.CreateCounter<long>("main.ai_text.sent", unit: "{field}", description: "Author text fields written into a listing state document, by field code.");
        _aiTextEmpty = meter.CreateCounter<long>("main.ai_text.empty_after_cleaning", unit: "{field}", description: "Author text fields with nothing left after contact removal, by field code.");
        _aiTextRemoved = meter.CreateCounter<long>("main.ai_text.removed", unit: "{item}", description: "E-mails, phones, links and handles cut out of the author text, by category.");
        _chipLookups = meter.CreateCounter<long>("main.chip.lookups", unit: "{lookup}", description: "Chip lookups after a save, by outcome (match, none, failed).");
        _chipFanOutListings = meter.CreateCounter<long>("main.chip.fanout_listings", unit: "{listing}", description: "Listings refreshed because a chip match was lost.");
        _erasureTombstones = meter.CreateCounter<long>("main.erasure.tombstones_written", unit: "{document}", description: "Erasure tombstones delivered to listing-state, by result (written, stale).");
        _erasureUnreadable = meter.CreateCounter<long>("main.erasure.unreadable_rows", unit: "{row}", description: "ListingErasedV1 outbox rows that could not be read and were closed without a tombstone.");
        _chipHoldsPublished = meter.CreateCounter<long>("main.chip.holds_published", unit: "{document}", description: "State documents published with the analysis hold.");
        _matchesRequests = meter.CreateCounter<long>("main.matches.requests", unit: "{request}", description: "Match list requests, by kind (chip, matches).");
        _matchDismissals = meter.CreateCounter<long>("main.matches.dismissals", unit: "{dismissal}", description: "Dismissals and undos, by kind (dismiss, undo, refused-confirmed).");
        _matchConfirmations = meter.CreateCounter<long>("main.matches.confirmations", unit: "{confirmation}", description: "Match confirmations (FEAT-029), by kind (chip, ai) and outcome (stored, resent, repeat).");
        _matchConfirmRefused = meter.CreateCounter<long>("main.matches.confirm_refused", unit: "{request}", description: "Match confirmations refused by a rule, by problem code (FEAT-029).");
        _matchNotices = meter.CreateCounter<long>("main.match_notices", unit: "{notice}", description: "Match notices, by source (chip, ai), outcome (pending, queued, skipped, carried, lapsed) and skip reason code.");
        _matchResultsScan = meter.CreateCounter<long>("main.match_results.scan", unit: "{document}", description: "AI result documents scanned for match e-mails, by outcome (ok, unreadable, unknown-listing).");
        meter.CreateObservableGauge(
            "main.match_notices.pending",
            () => Volatile.Read(ref _matchNoticesPending),
            unit: "{notice}",
            description: "Match notices waiting over a limit.");
        meter.CreateObservableGauge(
            "main.match_notices.oldest_age",
            () => Interlocked.Read(ref _matchNoticeOldestAgeMinutes),
            unit: "min",
            description: "Age of the oldest pending match notice.");
    }

    public void ListingCreated(string type) => _listingsCreated.Add(1, new KeyValuePair<string, object?>("type", type));

    public void PhotoRejected(string reason) => _photosRejected.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void PhotoProcessed(TimeSpan duration) => _photoProcessingDuration.Record(duration.TotalMilliseconds);

    public void RateLimitRejected(string policy) => _rateLimitRejected.Add(1, new KeyValuePair<string, object?>("policy", policy));

    public void SearchCompleted(TimeSpan duration) => _searchDuration.Record(duration.TotalMilliseconds);

    public void ModerationActionDone(string action) => _moderationActions.Add(1, new KeyValuePair<string, object?>("action", action));

    public void ReportFiled() => _reportsFiled.Add(1);

    public void UserErased() => _usersErased.Add(1);

    /// <summary>Sets the value the pending-photo-folders gauge reports (set by the retrier after each pass).</summary>
    public void SetPhotoFoldersPending(int count) => Volatile.Write(ref _photoFoldersPending, count);

    /// <summary>A contact request was sent; <paramref name="origin"/> is <c>listing</c> (asked about a listing) or <c>match</c> (a match confirmation, FEAT-029).</summary>
    public void ContactRequestCreated(string origin) => _contactRequestsCreated.Add(1, new KeyValuePair<string, object?>("origin", origin));

    public void ContactRequestCancelled(string cancelReason, int count = 1) =>
        _contactRequestsCancelled.Add(count, new KeyValuePair<string, object?>("reason", cancelReason));

    /// <summary>A contact call was refused because the caller's address is not verified; <paramref name="action"/> is <c>create</c> or <c>accept</c>.</summary>
    public void ContactRefusedUnverified(string action) => _contactRefusedUnverified.Add(1, new KeyValuePair<string, object?>("action", action));

    /// <summary>A listing creation was refused because the caller's address is not verified (FEAT-028, US-6).</summary>
    public void ListingCreateRefusedUnverified() => _listingsRefusedUnverified.Add(1);

    /// <summary>A listing was deleted for good; the tag is the lower-case name of <paramref name="reason"/> (<c>author</c> or <c>legacy</c>).</summary>
    public void ListingPurged(Main.Application.Listings.Retention.DeletionReason reason) =>
        _listingsPurged.Add(1, new KeyValuePair<string, object?>("reason", reason.ToString().ToLowerInvariant()));

    /// <summary>A purge tombstone was handed to listing-state; <paramref name="result"/> is <c>written</c> or <c>stale</c> (an erasure tombstone was already there).</summary>
    public void PurgeTombstoneWritten(string result) => _purgeTombstones.Add(1, new KeyValuePair<string, object?>("result", result));

    /// <summary>A retention warning e-mail was queued.</summary>
    public void RetentionWarningQueued() => _retentionWarnings.Add(1);

    /// <summary>A warning e-mail was recorded: <paramref name="result"/> is <c>sent</c> or <c>failed</c>.</summary>
    public void RetentionNoticeRecorded(Main.Application.Email.RetentionNoticeResult result) =>
        _retentionNotices.Add(1, new KeyValuePair<string, object?>("result", result.ToString().ToLowerInvariant()));

    /// <summary>The retention rule soft-deleted a listing; the tag is the lower-case name of <paramref name="path"/>.</summary>
    public void RetentionDeleted(Main.Application.Listings.Retention.RetentionDeletePath path) =>
        _retentionDeleted.Add(1, new KeyValuePair<string, object?>("path", path.ToString().ToLowerInvariant()));

    /// <summary>Sets the values of the retention gauges (set by the retention pass).</summary>
    public void SetRetentionBacklog(int due, TimeSpan oldestOverdue)
    {
        Volatile.Write(ref _retentionDue, due);
        Interlocked.Exchange(ref _retentionOverdueSeconds, (long)Math.Max(0, oldestOverdue.TotalSeconds));
    }

    /// <summary>The purge of one listing failed.</summary>
    public void ListingPurgeFailed() => _listingsPurgeFailed.Add(1);

    /// <summary>Sets the values of the purge-queue gauges (set by the purge pass).</summary>
    public void SetPurgeBacklog(int pending, TimeSpan oldestAge)
    {
        Volatile.Write(ref _purgePending, pending);
        Interlocked.Exchange(ref _purgeOldestAgeSeconds, (long)Math.Max(0, oldestAge.TotalSeconds));
    }

    public void ContactRequestRefused(string code) => _contactRequestsRefused.Add(1, new KeyValuePair<string, object?>("code", code));

    public void ContactRequestAccepted() => _contactRequestsAccepted.Add(1);

    public void ContactRequestDeclined() => _contactRequestsDeclined.Add(1);

    public void ContactRequestExpired(int count = 1) => _contactRequestsExpired.Add(count);

    public void EmailSent(string kind) => _emailsSent.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void EmailFailed(string kind, bool permanent) =>
        _emailsFailed.Add(1, new KeyValuePair<string, object?>("kind", kind), new KeyValuePair<string, object?>("permanent", permanent));

    public void EmailThrottled() => _emailsThrottled.Add(1);

    public void EmailDropped(string reason) => _emailsDropped.Add(1, new KeyValuePair<string, object?>("reason", reason));

    /// <summary>Sets the values the e-mail outbox gauges report (set by the dispatcher after each pass).</summary>
    public void SetEmailOutbox(int pending, TimeSpan oldestAge)
    {
        Volatile.Write(ref _emailsPending, pending);
        Interlocked.Exchange(ref _emailOldestAgeSeconds, (long)oldestAge.TotalSeconds);
    }
    public void AuthorTextSent(string field) => _aiTextSent.Add(1, new KeyValuePair<string, object?>("field", field));

    public void AuthorTextEmptyAfterCleaning(string field) => _aiTextEmpty.Add(1, new KeyValuePair<string, object?>("field", field));

    public void AuthorTextRemoved(string category, int count)
    {
        if (count > 0)
        {
            _aiTextRemoved.Add(count, new KeyValuePair<string, object?>("category", category));
        }
    }

    public void ChipLookup(string outcome) => _chipLookups.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void ChipFanOut(int count)
    {
        if (count > 0)
        {
            _chipFanOutListings.Add(count);
        }
    }

    public void ChipHoldPublished() => _chipHoldsPublished.Add(1);

    /// <summary>Unreadable erasure rows were closed without a tombstone (alert-able).</summary>
    public void ErasureRowUnreadable(int rows) => _erasureUnreadable.Add(rows);

    /// <summary>An erasure tombstone was delivered (<c>written</c>) or was already there (<c>stale</c>).</summary>
    public void ErasureTombstoneWritten(string result) => _erasureTombstones.Add(1, new KeyValuePair<string, object?>("result", result));

    public void MatchesRequest(string kind) => _matchesRequests.Add(1, new KeyValuePair<string, object?>("kind", kind));

    /// <summary>Counts a match notice outcome; <paramref name="reason"/> is the skip reason code or <c>none</c>.</summary>
    public void MatchNotice(string source, string outcome, string reason = "none", int count = 1)
    {
        if (count > 0)
        {
            _matchNotices.Add(count, new KeyValuePair<string, object?>("source", source), new KeyValuePair<string, object?>("outcome", outcome), new KeyValuePair<string, object?>("reason", reason));
        }
    }

    /// <summary>Counts scanned AI result documents by outcome (ok, unreadable, unknown-listing).</summary>
    public void MatchResultScanned(string outcome, int count = 1)
    {
        if (count > 0)
        {
            _matchResultsScan.Add(count, new KeyValuePair<string, object?>("outcome", outcome));
        }
    }

    /// <summary>Sets the values the pending match notice gauges report.</summary>
    public void SetMatchNoticesPending(int pending, TimeSpan oldestAge)
    {
        Volatile.Write(ref _matchNoticesPending, pending);
        Interlocked.Exchange(ref _matchNoticeOldestAgeMinutes, (long)oldestAge.TotalMinutes);
    }

    /// <summary>A match confirmation was handled: <paramref name="kind"/> is <c>chip</c> or <c>ai</c>, <paramref name="outcome"/> is <c>stored</c> (new feedback row and request), <c>resent</c> (new request after the cool-down, row existed) or <c>repeat</c> (nothing written).</summary>
    public void MatchConfirmation(string kind, string outcome) =>
        _matchConfirmations.Add(1, new KeyValuePair<string, object?>("kind", kind), new KeyValuePair<string, object?>("outcome", outcome));

    /// <summary>A match confirmation was refused by a rule (the stable problem code).</summary>
    public void MatchConfirmRefused(string code) => _matchConfirmRefused.Add(1, new KeyValuePair<string, object?>("code", code));

    public void MatchDismissal(string kind) => _matchDismissals.Add(1, new KeyValuePair<string, object?>("kind", kind));
}
