using FluentValidation;
using Main.Application.Abstractions;
using Main.Application.Listings;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Microsoft.Extensions.Logging;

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
    TimeProvider time,
    MainMetrics metrics,
    ILogger<ModerationActionRunner> logger)
{
    /// <summary>The change of one action.</summary>
    /// <param name="Kind">The audit action.</param>
    /// <param name="Resolution">How the open reports end.</param>
    /// <param name="Apply">The change to the listing (may throw <see cref="DomainException"/>); <see langword="null"/> when the listing stays as it is.</param>
    /// <param name="IsDone">True when a retried attempt finds the change already stored (a lost commit answer): then nothing is written again.</param>
    /// <param name="RequiresOpenReports">The action needs at least one open report (dismiss).</param>
    public sealed record Plan(
        ModerationActionKind Kind,
        ReportResolution Resolution,
        Action<Listing, string, DateTimeOffset>? Apply,
        Func<Listing, int, bool> IsDone,
        bool RequiresOpenReports);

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
        var attempts = 0;
        var resolved = 0;
        var done = false;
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

                    var listing = await listings.GetForUpdateAsync(command.ListingId, token);
                    if (listing is null || listing.IsDeleted)
                    {
                        denied = OperationResult<StaffListingView>.NotFound();
                        return false;
                    }

                    var open = await reports.GetOpenAsync(command.ListingId, token);
                    if (attempts > 1 && plan.IsDone(listing, open.Count))
                    {
                        // A retry after a lost commit answer: the action is already stored, which is what was asked for.
                        done = true;
                        return false;
                    }

                    if (plan.RequiresOpenReports && open.Count == 0)
                    {
                        denied = OperationResult<StaffListingView>.Conflict(ResultCodes.NoOpenReports);
                        return false;
                    }

                    plan.Apply?.Invoke(listing, reason, now);
                    foreach (var report in open)
                    {
                        report.Resolve(plan.Resolution, now);
                    }

                    audit.Add(ModerationAction.Create(ids.NewId(), listing.Id, command.ActorId, command.ActorEmail, plan.Kind, reason, now));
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

        Record(plan.Kind, command, resolved);
        return await StaffListingLoader.LoadAsync(listingQueries, moderationQueries, command.ListingId, cancellationToken);
    }

    private void Record(ModerationActionKind kind, ModerationCommand command, int resolved)
    {
        switch (kind)
        {
            case ModerationActionKind.Removed:
                metrics.ModerationActionDone("removed");
                MainLog.ListingRemoved(logger, command.ListingId, command.ActorId, resolved);
                break;
            case ModerationActionKind.Restored:
                metrics.ModerationActionDone("restored");
                MainLog.ListingRestored(logger, command.ListingId, command.ActorId, resolved);
                break;
            default:
                metrics.ModerationActionDone("reports-dismissed");
                MainLog.ReportsDismissed(logger, command.ListingId, command.ActorId, resolved);
                break;
        }
    }
}
