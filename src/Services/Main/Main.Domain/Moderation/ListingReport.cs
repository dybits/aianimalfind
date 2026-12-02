namespace Main.Domain.Moderation;

/// <summary>
/// A report of one listing by one signed-in user (US-6). One user can report a listing once. The reporter is visible to staff only.
/// A report is open until a moderator removes, restores or dismisses it, or the listing is deleted for good; the row itself is never deleted.
/// </summary>
public sealed class ListingReport
{
    /// <summary>The longest comment.</summary>
    public const int MaxCommentLength = 500;

    // For EF Core.
    private ListingReport()
    {
    }

    private ListingReport(Guid id, Guid listingId, Guid reporterId, ReportReason reason, string? comment, DateTimeOffset now)
    {
        Id = id;
        ListingId = listingId;
        ReporterId = reporterId;
        Reason = reason;
        Comment = comment;
        CreatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid ListingId { get; private set; }

    public Guid ReporterId { get; private set; }

    public ReportReason Reason { get; private set; }

    /// <summary>The reporter's comment (user text: never logged).</summary>
    public string? Comment { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public ReportResolution? Resolution { get; private set; }

    /// <summary>True until a moderator resolves the report.</summary>
    public bool IsOpen => ResolvedAt is null;

    /// <summary>Creates an open report. The comment is trimmed; an empty one is no comment.</summary>
    /// <exception cref="DomainException">The reason is not defined, or the comment is longer than 500 characters.</exception>
    public static ListingReport Create(Guid id, Guid listingId, Guid reporterId, ReportReason reason, string? comment, DateTimeOffset now)
    {
        if (!Enum.IsDefined(reason))
        {
            throw new DomainException("reason", DomainErrorCodes.ReasonInvalid);
        }

        var trimmed = comment?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            trimmed = null;
        }
        else if (trimmed.Length > MaxCommentLength)
        {
            throw new DomainException("comment", DomainErrorCodes.CommentTooLong);
        }
        else if (FreeText.HasUnsafeCharacters(trimmed, allowLineBreaks: true))
        {
            throw new DomainException("comment", DomainErrorCodes.CommentInvalid);
        }

        return new ListingReport(id, listingId, reporterId, reason, trimmed, now);
    }

    /// <summary>
    /// The listing was deleted for good (FEAT-028): the reporter's comment is erased and an open report ends as <see cref="ReportResolution.ListingDeleted"/>.
    /// The row itself stays (ids, reason code and times only). Calling it again changes nothing.
    /// </summary>
    public void ScrubForPurge(DateTimeOffset now)
    {
        Comment = null;
        Resolve(ReportResolution.ListingDeleted, now);
    }

    /// <summary>Resolves an open report. Resolving a report that is already resolved changes nothing (the first resolution stands).</summary>
    public void Resolve(ReportResolution resolution, DateTimeOffset now)
    {
        if (!IsOpen)
        {
            return;
        }

        if (!Enum.IsDefined(resolution))
        {
            throw new ArgumentOutOfRangeException(nameof(resolution));
        }

        ResolvedAt = now;
        Resolution = resolution;
    }
}
