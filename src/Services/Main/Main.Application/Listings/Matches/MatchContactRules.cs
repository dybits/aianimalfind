using Main.Application.ContactRequests;
using Main.Domain.ContactRequests;

namespace Main.Application.Listings.Matches;

/// <summary>What the author of a listing can do about one match (FEAT-029). Highest precedence first in <see cref="MatchContactRules.Evaluate"/>.</summary>
public enum MatchContactState
{
    /// <summary>Nothing stands in the way: the confirm control is shown (with "send again" when the author confirmed earlier).</summary>
    Available,

    /// <summary>The author's request about the counterpart is open (a plain contact request counts too).</summary>
    Waiting,

    /// <summary>An earlier request ended without acceptance less than the cool-down ago.</summary>
    CoolDown,

    /// <summary>A request was accepted: the addresses were exchanged.</summary>
    Exchanged,

    /// <summary>The other person already marked the pair as a match and their request is open.</summary>
    Received,
}

/// <summary>What the confirm endpoint does for the pair (the daily limit is checked after this).</summary>
public enum MatchContactDecision
{
    /// <summary>Send a new request.</summary>
    Proceed,

    /// <summary>The author confirmed already and the request is Open or Accepted: answer 200 and write nothing.</summary>
    AlreadyConfirmed,

    /// <summary>Addresses were exchanged without a confirmation: 409 <c>contact-already-shared</c>.</summary>
    AlreadyShared,

    /// <summary>The other person's match request is open: 409 <c>match-request-received</c>.</summary>
    RequestReceived,

    /// <summary>The author has a plain open contact request to the counterpart and never confirmed: 409 <c>contact-request-open</c>.</summary>
    RequestOpen,

    /// <summary>Wait for the cool-down: 409 <c>contact-cooldown</c>.</summary>
    CoolDown,
}

/// <summary>The result of <see cref="MatchContactRules.Evaluate"/>: the card state and the decision always come from one evaluation, so the button and the refusal agree.</summary>
public sealed record MatchContactEvaluation(MatchContactState State, MatchContactDecision Decision, DateTimeOffset? AvailableAgainAt, Guid? ReceivedRequestId);

/// <summary>
/// The single rule of the match contact state (FEAT-029, 02-architecture.md section 3.1 step 10), a pure function over plain facts. The confirm handler and
/// <c>GET /matches</c> both call it. Precedence: Exchanged, Received, Waiting, CoolDown, Available. An Open request past its expiry counts as ended
/// (lazy, nothing is written). The repeat and cool-down arithmetic is <see cref="PairRules"/>, not repeated here.
/// </summary>
public static class MatchContactRules
{
    public static MatchContactEvaluation Evaluate(DateTimeOffset? confirmedAt, MatchContactFacts facts, DateTimeOffset now, TimeSpan cooldown)
    {
        ArgumentNullException.ThrowIfNull(facts);

        var mine = PairRules.Evaluate(facts.Mine, now, cooldown);
        var confirmed = confirmedAt is not null;

        if (mine.Outcome == PairOutcome.AlreadyShared || facts.Reverse.Any(request => request.Status == ContactRequestStatus.Accepted))
        {
            return new MatchContactEvaluation(
                MatchContactState.Exchanged,
                confirmed ? MatchContactDecision.AlreadyConfirmed : MatchContactDecision.AlreadyShared,
                null,
                null);
        }

        var received = facts.Reverse
            .Where(request => request.Status == ContactRequestStatus.Open && now < request.ExpiresAt)
            .OrderBy(request => request.ExpiresAt)
            .ThenBy(request => request.RequestId)
            .FirstOrDefault();
        if (received is not null)
        {
            return new MatchContactEvaluation(MatchContactState.Received, MatchContactDecision.RequestReceived, null, received.RequestId);
        }

        return mine.Outcome switch
        {
            PairOutcome.RequestOpen => new MatchContactEvaluation(
                MatchContactState.Waiting,
                confirmed ? MatchContactDecision.AlreadyConfirmed : MatchContactDecision.RequestOpen,
                null,
                null),
            PairOutcome.CoolDown => new MatchContactEvaluation(MatchContactState.CoolDown, MatchContactDecision.CoolDown, mine.AvailableAgainAt, null),
            _ => new MatchContactEvaluation(MatchContactState.Available, MatchContactDecision.Proceed, null, null),
        };
    }
}
