namespace Auth.Infrastructure.Email;

/// <summary>The persisted send times of the Auth e-mail budget (FEAT-018). Timestamps only.</summary>
internal interface IEmailSendLog
{
    /// <summary>The send times that are not older than one hour at <paramref name="now"/>, oldest first.</summary>
    Task<IReadOnlyList<DateTimeOffset>> LoadRecentAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Records one send and deletes the rows older than one hour. Joins the current transaction of the same database context when there is one.</summary>
    Task RecordAsync(DateTimeOffset sentAt, CancellationToken cancellationToken);
}
