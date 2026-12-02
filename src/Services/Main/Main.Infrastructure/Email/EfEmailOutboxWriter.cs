using Main.Application.Abstractions;
using Main.Application.Email;
using Main.Domain.Email;
using Main.Infrastructure.Persistence;

namespace Main.Infrastructure.Email;

/// <summary>
/// Adds e-mail rows to the current context, so the next <c>SaveChanges</c> writes them in the same transaction as the change that caused
/// them (FEAT-011, ADR-0023). The row holds ids only; nothing is read or sent here.
/// </summary>
internal sealed class EfEmailOutboxWriter(MainDbContext db, ISequentialIdGenerator ids) : IEmailOutboxWriter
{
    public void Queue(EmailKind kind, Guid recipientUserId, Guid? counterpartUserId, Guid? contactRequestId, DateTimeOffset now) =>
        db.EmailOutbox.Add(EmailOutboxItem.Create(ids.NewId(), kind, recipientUserId, counterpartUserId, contactRequestId, now));

    public void QueueRetentionWarning(Guid recipientUserId, DateTimeOffset now) =>
        db.EmailOutbox.Add(EmailOutboxItem.CreateRetentionWarning(ids.NewId(), recipientUserId, now));

    public void QueueMatch(EmailKind kind, Guid matchNoticeId, Guid recipientUserId, DateTimeOffset now) =>
        db.EmailOutbox.Add(EmailOutboxItem.CreateMatch(ids.NewId(), kind, matchNoticeId, recipientUserId, now));
}
