namespace Auth.Infrastructure.Email;

/// <summary>
/// One send of the shared Auth e-mail budget (FEAT-018, SEC-013-04): the moment Auth handed a mail to the provider (or was about to). It exists so a
/// restart does not hand out the hourly budget a second time. Timestamps only: no user id, no address, no message id (privacy). Rows older than
/// one hour are deleted on every insert.
/// </summary>
internal sealed class EmailSendLogEntry
{
    /// <summary>EF Core sequential GUID.</summary>
    public Guid Id { get; set; }

    /// <summary>When the mail was handed over (UTC).</summary>
    public DateTimeOffset SentAt { get; set; }
}
