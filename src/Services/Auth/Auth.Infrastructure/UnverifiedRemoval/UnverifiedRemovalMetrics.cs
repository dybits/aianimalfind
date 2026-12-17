using System.Diagnostics.Metrics;
using Auth.Infrastructure.Audit;

namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>
/// Counters of the automatic removal (FEAT-040, ADR-0043) on the Auth meter. They carry no address, no id and no account data: only a fixed
/// <c>reason</c> tag on the "kept" counter.
/// </summary>
public sealed class UnverifiedRemovalMetrics
{
    /// <summary>Kept because Main holds a listing of the user.</summary>
    public const string Listing = "listing";

    /// <summary>Kept because Main holds a contact request of the user.</summary>
    public const string ContactRequest = "contact_request";

    /// <summary>Kept because Main already knows the address as verified.</summary>
    public const string VerifiedInMain = "verified_in_main";

    /// <summary>Kept because the account changed under the lock (verified, role, login, kept, moment moved).</summary>
    public const string Changed = "changed";

    /// <summary>Kept because the person asked for a new link in the last hour.</summary>
    public const string FreshLink = "fresh_link";

    /// <summary>Kept because Main gave no clear answer.</summary>
    public const string Unclear = "unclear";

    /// <summary>Kept because the account was gone already.</summary>
    public const string AlreadyGone = "already_gone";

    /// <summary>Kept because the role lock was not granted.</summary>
    public const string Busy = "busy";

    private readonly Counter<long> _removed;
    private readonly Counter<long> _kept;
    private readonly Counter<long> _failed;
    private int _due;

    public UnverifiedRemovalMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        var meter = meterFactory.Create(AuthMetrics.MeterName);
        _removed = meter.CreateCounter<long>("auth.unverified_removal.removed", unit: "{account}", description: "Accounts removed because their e-mail address was never verified.");
        _kept = meter.CreateCounter<long>("auth.unverified_removal.kept", unit: "{account}", description: "Due or candidate accounts that were kept, by reason (listing, contact_request, verified_in_main, changed, fresh_link, unclear, already_gone, busy).");
        _failed = meter.CreateCounter<long>("auth.unverified_removal.failed", unit: "{account}", description: "Removals that failed with an error; the account is kept.");
        meter.CreateObservableGauge(
            "auth.unverified_removal.due",
            () => Volatile.Read(ref _due),
            unit: "{account}",
            description: "Accounts due for removal at the last run.");
    }

    /// <summary>One account removed.</summary>
    public void Removed() => _removed.Add(1);

    /// <summary>One account kept, with one of the fixed reasons of this class.</summary>
    public void Kept(string reason) => _kept.Add(1, new KeyValuePair<string, object?>("reason", reason));

    /// <summary>One removal failed.</summary>
    public void Failed() => _failed.Add(1);

    /// <summary>The number of accounts due at the last run.</summary>
    public void SetDue(int due) => Volatile.Write(ref _due, due);
}
