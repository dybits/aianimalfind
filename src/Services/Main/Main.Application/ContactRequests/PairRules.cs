using Main.Domain.ContactRequests;

namespace Main.Application.ContactRequests;

/// <summary>What the earlier requests of a pair (requester, listing) allow now.</summary>
public enum PairOutcome
{
    /// <summary>Nothing stands in the way of a new request.</summary>
    Free,

    /// <summary>An earlier request was accepted: the addresses were exchanged already (BR-3).</summary>
    AlreadyShared,

    /// <summary>A request is still waiting for the answer (BR-3).</summary>
    RequestOpen,

    /// <summary>An earlier request ended without acceptance less than the cool-down ago (A3).</summary>
    CoolDown,
}

/// <summary>The outcome and its time: the sending time of the open request, or the time the cool-down ends.</summary>
public sealed record PairDecision(PairOutcome Outcome, DateTimeOffset? OpenSentAt = null, DateTimeOffset? AvailableAgainAt = null);

/// <summary>
/// The rules about repeating a request for the same listing, as one pure function used by the send handler and the eligibility query, so
/// the button and the refusal always agree. An Open request past its expiry counts as Expired (BR-5). The cool-down is the same for a
/// decline, an expiry, every cancellation and a withdrawal, so the time never tells the requester which one ended the request (BR-9).
/// </summary>
public static class PairRules
{
    public static PairDecision Evaluate(IEnumerable<PairEntry> entries, DateTimeOffset now, TimeSpan cooldown)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var list = entries.ToList();

        if (list.Any(entry => entry.Status == ContactRequestStatus.Accepted))
        {
            return new PairDecision(PairOutcome.AlreadyShared);
        }

        var open = list.Where(entry => entry.Status == ContactRequestStatus.Open && now < entry.ExpiresAt).MaxBy(entry => entry.CreatedAt);
        if (open is not null)
        {
            return new PairDecision(PairOutcome.RequestOpen, OpenSentAt: open.CreatedAt);
        }

        DateTimeOffset? until = null;
        foreach (var entry in list)
        {
            var ended = EndedAt(entry);
            if (ended is null)
            {
                continue;
            }

            var candidate = ended.Value + cooldown;
            if (candidate > now && (until is null || candidate > until))
            {
                until = candidate;
            }
        }

        return until is null ? new PairDecision(PairOutcome.Free) : new PairDecision(PairOutcome.CoolDown, AvailableAgainAt: until);
    }

    /// <summary>When the request ended without acceptance: the stored closing time, or the expiry time of an Open request that is overdue; <see langword="null"/> for a request still open.</summary>
    private static DateTimeOffset? EndedAt(PairEntry entry) => entry.Status switch
    {
        ContactRequestStatus.Open => entry.ExpiresAt,
        ContactRequestStatus.Accepted => null,
        _ => entry.ClosedAt ?? entry.ExpiresAt,
    };
}
