using FluentValidation;
using Main.Application.Abstractions;
using Main.Application.Listings;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Authors;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Reports;

/// <summary><c>POST /api/listings/{id}/reports</c>: a signed-in user reports an Active listing of someone else (US-6).</summary>
/// <param name="UserId">The token <c>sub</c> of the reporter.</param>
/// <param name="Email">The token <c>email</c> claim (stored in the author snapshot so staff can see who reported). Personal data.</param>
/// <param name="ListingId">The listing from the route.</param>
/// <param name="Reason">Why the listing is reported.</param>
/// <param name="Comment">An optional comment of up to 500 characters. User text: never logged.</param>
public sealed record ReportListingCommand(Guid UserId, string Email, Guid ListingId, ReportReason Reason, string? Comment)
{
    public override string ToString() => "[redacted]";
}

/// <summary>Validates <see cref="ReportListingCommand"/>: a defined reason and a comment of at most 500 characters.</summary>
public sealed class ReportListingValidator : AbstractValidator<ReportListingCommand>
{
    public ReportListingValidator()
    {
        RuleFor(command => command.Reason).IsInEnum().OverridePropertyName("reason").WithMessage(DomainErrorCodes.ReasonInvalid);
        RuleFor(command => command.Comment)
            .Must(comment => comment is null || comment.Trim().Length <= ListingReport.MaxCommentLength)
            .OverridePropertyName("comment")
            .WithMessage(DomainErrorCodes.CommentTooLong);
        RuleFor(command => command.Comment)
            .Must(comment => comment is null || !FreeText.HasUnsafeCharacters(comment, allowLineBreaks: true))
            .OverridePropertyName("comment")
            .WithMessage(DomainErrorCodes.CommentInvalid);
    }
}

/// <summary>
/// Files the report. Only an Active listing can be reported (anything else is the one 404); the author cannot report their own
/// listing (403 <c>own-listing</c>); a user reports a listing once (409 <c>already-reported</c>, the unique index is the real guard);
/// and at most <see cref="ListingsOptions.ReportsPerHour"/> reports per rolling hour (429 <c>report-limit</c>, counted in the database).
/// </summary>
public sealed class ReportListingHandler(
    IValidator<ReportListingCommand> validator,
    IListingQueries listings,
    IReportRepository reports,
    IAuthorDirectory authors,
    IUnitOfWork unitOfWork,
    ISequentialIdGenerator ids,
    TimeProvider time,
    IOptions<ListingsOptions> options,
    MainMetrics metrics,
    ILogger<ReportListingHandler> logger)
{
    private static readonly TimeSpan _window = TimeSpan.FromHours(1);

    public async Task<OperationResult<bool>> HandleAsync(ReportListingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var validation = await validator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            return OperationResult<bool>.Invalid(ValidationErrors.From(validation));
        }

        var now = time.GetUtcNow();

        try
        {
            var row = await listings.GetPublicAsync(command.ListingId, cancellationToken);
            if (row is null || row.IsDeleted || row.Status != ListingStatus.Active)
            {
                return OperationResult<bool>.NotFound();
            }

            if (row.AuthorId == command.UserId)
            {
                return OperationResult<bool>.Forbidden(ResultCodes.OwnListing);
            }

            var reportId = ids.NewId();
            var attempts = 0;
            OperationResult<bool>? denied = null;
            await unitOfWork.RunAsync(
                async token =>
                {
                    attempts++;
                    denied = null;

                    // The per-user lock serialises this user's writes: the rate cap below cannot be passed by a burst of parallel
                    // requests, and the author upsert cannot race another first write of the same user.
                    if (!await unitOfWork.AcquireUserQuotaLockAsync(command.UserId, token))
                    {
                        denied = OperationResult<bool>.Conflict(ResultCodes.TryAgain);
                        return false;
                    }

                    // The listing may have been deleted, closed or removed since the first look (FEAT-028: reports outlive their listing, so the database no longer refuses
                    // a report about a purged one). The row stays locked until the commit, so the purge cannot delete it between this check and the insert.
                    if (!await reports.LockActiveListingAsync(command.ListingId, token))
                    {
                        denied = OperationResult<bool>.NotFound();
                        return false;
                    }

                    if (await reports.ExistsAsync(command.ListingId, command.UserId, token))
                    {
                        // On a retry after a lost commit answer the report is already stored, which is what was asked for.
                        if (attempts == 1)
                        {
                            denied = OperationResult<bool>.Conflict(ResultCodes.AlreadyReported);
                        }

                        return false;
                    }

                    var activity = await reports.GetActivityAsync(command.UserId, now - _window, token);
                    if (activity.Count >= options.Value.ReportsPerHour)
                    {
                        var retryAfter = (activity.Oldest ?? now) + _window - now;
                        denied = OperationResult<bool>.TooManyRequests(ResultCodes.ReportLimit, retryAfter > TimeSpan.Zero ? retryAfter : TimeSpan.FromSeconds(1));
                        return false;
                    }

                    await authors.UpsertAsync(command.UserId, command.Email, now, token);
                    reports.Add(ListingReport.Create(reportId, command.ListingId, command.UserId, command.Reason, command.Comment, now));
                    await unitOfWork.SaveChangesAsync(token);
                    return true;
                },
                cancellationToken);

            if (denied is not null)
            {
                return denied;
            }
        }
        catch (AccountErasedException)
        {
            // A still-valid token of a deleted account (FEAT-010): nothing may be written.
            MainLog.ErasedAccountWriteRefused(logger, command.UserId, "report");
            return OperationResult<bool>.Unauthorized(ResultCodes.AccountDeleted);
        }
        catch (DomainException exception)
        {
            return ListingFailures.From<bool>(exception);
        }
        catch (UniqueConstraintViolationException)
        {
            // Under the lock only the report index can refuse the row, but do not name it from the exception alone: look.
            return await ReportExistsAsync(command, cancellationToken)
                ? OperationResult<bool>.Conflict(ResultCodes.AlreadyReported)
                : OperationResult<bool>.Conflict(ResultCodes.TryAgain);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.ReportFailed(logger, command.UserId, exception.GetType().Name);
            return OperationResult<bool>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        metrics.ReportFiled();
        MainLog.ListingReported(logger, command.ListingId, command.UserId, command.Reason);
        return OperationResult<bool>.Created(true);
    }

    private async Task<bool> ReportExistsAsync(ReportListingCommand command, CancellationToken cancellationToken)
    {
        try
        {
            return await reports.ExistsAsync(command.ListingId, command.UserId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
    }
}
