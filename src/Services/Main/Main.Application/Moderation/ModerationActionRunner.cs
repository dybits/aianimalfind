using FluentValidation;
using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings;
using Main.Application.Listings.ChipMatching;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Moderation;

/// <summary>
/// The one transaction every moderator action shares (US-7): load the listing, apply the change to the aggregate (the row version
/// makes two moderators acting at once a 409), resolve the open reports, write exactly one audit entry. Nothing is written when the
/// input is invalid, the listing is unknown or deleted, or the state does not allow the action.
/// </summary>
public sealed class ModerationActionRunner(
    IValidator<ModerationCommand> validator,
    IUnitOfWork unitOfWork,
    IListingRepository listings,
    IReportRepository reports,
    IModerationAuditWriter audit,
    ISequentialIdGenerator ids,
    IListingQueries listingQueries,
    IModerationQueries moderationQueries,
    IQuotaCounter quota,
    IContactRequestLifecycle contactRequests,
    IOutbox outbox,
    IListingStateSignal signal,
    ChipFanOut chipFanOut,
    IOptions<ListingsOptions> options,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<ModerationActionRunner> logger)
{
    private static readonly TimeSpan _dailyWindow = TimeSpan.FromHours(24);

    /// <summary>The change of one action.</summary>
    /// <param name="Kind">The audit action.</param>
    /// <param name="Resolution">How the open reports end.</param>
    /// <param name="Apply">The change to the listing (may throw <see cref="DomainException"/>); the flag tells whether the author's Active cap is reached. Returns the outcome of a restore; <see langword="null"/> otherwise.</param>
    /// <param name="IsDone">True when a retried attempt finds the listing already in the wanted state without an audit entry of this request: another moderator acted, so the answer is 409.</param>
    /// <param name="RequiresOpenReports">The action needs at least one open report (dismiss).</param>
    /// <param name="UsesAuthorQuota">The action can raise the author's Active count (restore): it takes the author's quota lock, then counts, then applies.</param>
    public sealed record Plan(
        ModerationActionKind Kind,
        ReportResolution Resolution,
        Func<Listing, string, DateTimeOffset, bool, RestoreOutcome?>? Apply,
        Func<Listing, int, bool> IsDone,
        bool RequiresOpenReports,
        bool UsesAuthorQuota = false);

    public async Task<OperationResult<StaffListingView>> RunAsync(ModerationCommand command, Plan plan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(plan);

        var validation = await validator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            return OperationResult<StaffListingView>.Invalid(ValidationErrors.From(validation));
        }

        var reason = ModerationReason.Normalize(command.Reason);
        var now = time.GetUtcNow();
        var auditId = ids.NewId();
        var attempts = 0;
        var resolved = 0;
        var done = false;
        RestoreOutcome? outcome = null;
        var contactOutcome = default(ContactLifecycleOutcome);
        OperationResult<StaffListingView>? denied = null;

        try
        {
            await unitOfWork.RunAsync(
                async token =>
                {
                    attempts++;
                    done = false;
                    denied = null;
                    resolved = 0;
                    outcome = null;
                    contactOutcome = default;

                    var listing = await listings.GetForUpdateAsync(command.ListingId, token);
                    if (listing is null || listing.IsDeleted)
                    {
                        denied = OperationResult<StaffListingView>.NotFound();
                        return false;
                    }

                    if (plan.UsesAuthorQuota && !await unitOfWork.AcquireUserQuotaLockAsync(listing.AuthorId, token))
                    {
                        denied = OperationResult<StaffListingView>.Conflict(ResultCodes.TryAgain);
                        return false;
                    }

                    if (attempts > 1)
                    {
                        // A retry: did the earlier attempt's own audit entry make it? Only then is the action ours and already stored.
                        if (await audit.ExistsAsync(auditId, token))
                        {
                            done = true;
                            return false;
                        }
                    }

                    var open = await reports.GetOpenAsync(command.ListingId, token);
                    if (attempts > 1 && plan.IsDone(listing, open.Count))
                    {
                        // The state is as asked for, but not by this request (no audit entry of ours): another moderator acted first.
                        denied = OperationResult<StaffListingView>.Conflict(DomainErrorCodes.ListingModified);
                        return false;
                    }

                    if (plan.RequiresOpenReports && open.Count == 0)
                    {
                        denied = OperationResult<StaffListingView>.Conflict(ResultCodes.NoOpenReports);
                        return false;
                    }

                    // The count is needed only when the listing would come back Active, and only under the author's lock.
                    var limitReached = plan.UsesAuthorQuota && listing.RestoresAsActive
                        && (await quota.GetAsync(listing.AuthorId, now - _dailyWindow, token)).ActiveCount >= options.Value.ActiveLimit;
                    var wasActive = listing.Status == ListingStatus.Active;
                    outcome = plan.Apply?.Invoke(listing, reason, now, limitReached);

                    // A removed listing leaves Active: its open contact requests are cancelled, silently for its author (A9). Restoring never revives them.
                    if (plan.Kind == ModerationActionKind.Removed)
                    {
                        contactOutcome = await contactRequests.OnListingLeftActiveAsync(listing.Id, now, ownerDeleted: false, token);

                        // A removed Active listing is no chip counterpart any more (a Closed one already was none; a restore is a gain, no push).
                        if (wasActive)
                        {
                            await chipFanOut.OnLossAsync(listing.Id, listing.Type, listing.AuthorId, listing.ChipNumber, now, token);
                        }
                    }

                    foreach (var report in open)
                    {
                        report.Resolve(plan.Resolution, now);
                    }

                    audit.Add(ModerationAction.Create(
                        auditId,
                        listing.Id,
                        command.ActorId,
                        command.ActorEmail,
                        plan.Kind,
                        reason,
                        now,
                        plan.Kind == ModerationActionKind.Removed ? ListingStatus.Removed : outcome?.Result,
                        outcome?.ActiveLimitApplied ?? false));

                    if (plan.Kind is ModerationActionKind.Removed or ModerationActionKind.Restored)
                    {
                        outbox.AddListingStateChanged(listing.Id, now);
                    }

                    await unitOfWork.SaveChangesAsync(token);
                    resolved = open.Count;
                    done = true;
                    return true;
                },
                cancellationToken);
        }
        catch (DomainException exception)
        {
            return ListingFailures.From<StaffListingView>(exception);
        }
        catch (ListingConcurrencyException)
        {
            return OperationResult<StaffListingView>.Conflict(DomainErrorCodes.ListingModified);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.ModerationFailed(logger, command.ListingId, exception.GetType().Name);
            return OperationResult<StaffListingView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        if (!done)
        {
            return denied ?? OperationResult<StaffListingView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        contactRequests.Committed(contactOutcome);
        if (plan.Kind is ModerationActionKind.Removed or ModerationActionKind.Restored)
        {
            signal.Notify();
        }

        var view = await StaffListingLoader.LoadAsync(listingQueries, moderationQueries, command.ListingId, cancellationToken);

        // The notice is for this response only and is not stored: the audit row carries the facts. After a retry that found its own
        // earlier entry (outcome unknown), the newest entry of the loaded view says what happened.
        var newest = view.IsSuccess && view.Value.Audit.Count > 0 ? view.Value.Audit[0] : null;
        var resultingStatus = outcome?.Result ?? newest?.ResultingStatus;
        var capApplied = outcome?.ActiveLimitApplied ?? (plan.Kind == ModerationActionKind.Restored && newest is { ActiveLimitApplied: true });
        Record(plan.Kind, command, resolved, resultingStatus, capApplied);

        return plan.Kind == ModerationActionKind.Restored && capApplied && view.IsSuccess
            ? OperationResult<StaffListingView>.Ok(view.Value with { ActionNotice = StaffListingView.RestoredAsClosedActiveLimit })
            : view;
    }

    private void Record(ModerationActionKind kind, ModerationCommand command, int resolved, ListingStatus? resultingStatus, bool capApplied)
    {
        switch (kind)
        {
            case ModerationActionKind.Removed:
                metrics.ModerationActionDone("removed");
                MainLog.ListingRemoved(logger, command.ListingId, command.ActorId, resolved);
                break;
            case ModerationActionKind.Restored:
                var statusName = resultingStatus?.ToString() ?? "unknown";
                metrics.ModerationActionDone(capApplied ? "restored-as-closed" : "restored");
                MainLog.ListingRestored(logger, command.ListingId, command.ActorId, resolved, statusName, capApplied);
                break;
            default:
                metrics.ModerationActionDone("reports-dismissed");
                MainLog.ReportsDismissed(logger, command.ListingId, command.ActorId, resolved);
                break;
        }
    }
}
