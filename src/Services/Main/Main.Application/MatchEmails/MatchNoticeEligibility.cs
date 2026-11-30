using Main.Domain.MatchNotices;

namespace Main.Application.MatchEmails;

/// <summary>What the eligibility rules say about one directed pair.</summary>
/// <param name="SkipReason">The reason to skip the notice for good, or <see langword="null"/>.</param>
/// <param name="Hold">True when nothing is wrong yet but the recipient's address is not (yet) known to be verified: the notice waits, it is not skipped.</param>
public readonly record struct EligibilityDecision(MatchSkipReason? SkipReason, bool Hold)
{
    /// <summary>The pair may be mailed.</summary>
    public static EligibilityDecision Eligible { get; } = new(null, false);

    /// <summary>True when the pair may be mailed now.</summary>
    public bool IsEligible => SkipReason is null && !Hold;
}

/// <summary>
/// The eligibility rules of a match mail (FEAT-025), shared by the detection, the queue pass and the dispatcher (send time), so all three agree.
/// Pure: the facts come from <see cref="IMatchEligibilityQueries"/>.
/// <list type="number">
/// <item>both listings are live (Active, not deleted), of opposite types and by different authors - otherwise <see cref="MatchSkipReason.NotEligible"/>;</item>
/// <item>the recipient's account exists and is not erased - <see cref="MatchSkipReason.RecipientErased"/>;</item>
/// <item>AI only: the recipient did not switch the mails off (<see cref="MatchSkipReason.OptedOut"/>), did not dismiss the counterpart
/// (<see cref="MatchSkipReason.Dismissed"/>), and the recipient's listing has no live chip match (<see cref="MatchSkipReason.ChipHold"/>; not asked at send time);</item>
/// <item>the recipient's address is verified - otherwise the notice is held (the snapshot of the claim is refreshed by the recipient's next call).</item>
/// </list>
/// Chip mails are a service notice: opt-out, dismissal and the chip hold are never asked for them.
/// </summary>
public static class MatchNoticeEligibility
{
    /// <summary>Evaluates a directed pair for a source.</summary>
    /// <param name="source">Chip or AI.</param>
    /// <param name="facts">The facts of the pair.</param>
    /// <param name="atSend">True at send time: the chip hold only keeps an AI notice from being queued, it never stops a queued one.</param>
    public static EligibilityDecision Evaluate(MatchNoticeSource source, PairFacts facts, bool atSend = false)
    {
        ArgumentNullException.ThrowIfNull(facts);

        if (!facts.Known || !facts.ListingLive || !facts.CounterpartLive || !facts.OppositeTypes || facts.SameAuthor)
        {
            return new EligibilityDecision(MatchSkipReason.NotEligible, false);
        }

        if (!facts.RecipientKnown || facts.RecipientErased)
        {
            return new EligibilityDecision(MatchSkipReason.RecipientErased, false);
        }

        if (source == MatchNoticeSource.Ai)
        {
            if (!facts.AiOptedIn)
            {
                return new EligibilityDecision(MatchSkipReason.OptedOut, false);
            }

            if (facts.Dismissed)
            {
                return new EligibilityDecision(MatchSkipReason.Dismissed, false);
            }

            if (!atSend && facts.ChipHold)
            {
                return new EligibilityDecision(MatchSkipReason.ChipHold, false);
            }
        }

        return facts.RecipientVerified ? EligibilityDecision.Eligible : new EligibilityDecision(null, true);
    }

    /// <summary>The metric/log text of a skip reason.</summary>
    public static string CodeOf(MatchSkipReason reason) => reason switch
    {
        MatchSkipReason.Baseline => "baseline",
        MatchSkipReason.NotEligible => "not-eligible",
        MatchSkipReason.RecipientUnverified => "unverified",
        MatchSkipReason.RecipientErased => "erased",
        MatchSkipReason.OptedOut => "opted-out",
        MatchSkipReason.Dismissed => "dismissed",
        MatchSkipReason.ChipHold => "chip-hold",
        MatchSkipReason.NoLongerStrong => "no-longer-strong",
        MatchSkipReason.Expired => "expired",
        _ => "unknown",
    };

    /// <summary>The metric/log text of a source.</summary>
    public static string CodeOf(MatchNoticeSource source) => source == MatchNoticeSource.Chip ? "chip" : "ai";
}
