using Main.Application.Email;

namespace Main.Infrastructure.Email;

/// <summary>
/// The context lookup of the e-mail foundation (FEAT-011 PR 1): contact requests do not exist yet, so there is nothing to describe and
/// a mail that names one is dropped without sending. The contact-request PR replaces this registration with the one that reads the
/// request and its listing.
/// </summary>
internal sealed class NoContactRequestEmailContextLookup : IEmailContextLookup
{
    public Task<EmailContext?> FindAsync(Guid contactRequestId, CancellationToken cancellationToken) => Task.FromResult<EmailContext?>(null);
}
