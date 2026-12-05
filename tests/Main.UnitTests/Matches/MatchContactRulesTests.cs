using Main.Application.ContactRequests;
using Main.Application.Listings.Matches;
using Main.Domain.ContactRequests;

namespace Main.UnitTests.Matches;

/// <summary>The one rule behind the card state and the confirm decision (FEAT-029 T3, BR-4/5/8/9).</summary>
public sealed class MatchContactRulesTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan _cooldown = TimeSpan.FromHours(24);
    private static readonly DateTimeOffset _confirmed = _now.AddDays(-3);
    private static readonly Guid _reverseId = Guid.Parse("33333333-0000-0000-0000-000000000001");

    public enum Mine
    {
        None,
        Open,
        OverdueOpen,
        Declined,
        Accepted,
    }

    public enum Reverse
    {
        None,
        Open,
        OverdueOpen,
        Accepted,
    }

    private static IReadOnlyList<PairEntry> Entries(Mine mine) => mine switch
    {
        Mine.Open => [new PairEntry(ContactRequestStatus.Open, _now.AddDays(-1), _now.AddDays(6), null)],
        Mine.OverdueOpen => [new PairEntry(ContactRequestStatus.Open, _now.AddDays(-9), _now.AddDays(-2), null)],
        Mine.Declined => [new PairEntry(ContactRequestStatus.Declined, _now.AddDays(-2), _now.AddDays(5), _now.AddHours(-1))],
        Mine.Accepted => [new PairEntry(ContactRequestStatus.Accepted, _now.AddDays(-2), _now.AddDays(5), _now.AddDays(-1))],
        _ => [],
    };

    private static IReadOnlyList<ReverseRequestFact> Reversed(Reverse reverse) => reverse switch
    {
        Reverse.Open => [new ReverseRequestFact(_reverseId, ContactRequestStatus.Open, _now.AddDays(5))],
        Reverse.OverdueOpen => [new ReverseRequestFact(_reverseId, ContactRequestStatus.Open, _now.AddMinutes(-1))],
        Reverse.Accepted => [new ReverseRequestFact(_reverseId, ContactRequestStatus.Accepted, _now.AddDays(5))],
        _ => [],
    };

    private static (MatchContactState State, MatchContactDecision Decision) Expected(bool confirmed, Mine mine, Reverse reverse)
    {
        if (mine == Mine.Accepted || reverse == Reverse.Accepted)
        {
            return (MatchContactState.Exchanged, confirmed ? MatchContactDecision.AlreadyConfirmed : MatchContactDecision.AlreadyShared);
        }

        if (reverse == Reverse.Open)
        {
            return (MatchContactState.Received, MatchContactDecision.RequestReceived);
        }

        return mine switch
        {
            Mine.Open => (MatchContactState.Waiting, confirmed ? MatchContactDecision.AlreadyConfirmed : MatchContactDecision.RequestOpen),
            Mine.Declined => (MatchContactState.CoolDown, MatchContactDecision.CoolDown),
            _ => (MatchContactState.Available, MatchContactDecision.Proceed),
        };
    }

    public static TheoryData<bool, Mine, Reverse> Combinations()
    {
        var data = new TheoryData<bool, Mine, Reverse>();
        foreach (var confirmed in new[] { false, true })
        {
            foreach (var mine in Enum.GetValues<Mine>())
            {
                foreach (var reverse in Enum.GetValues<Reverse>())
                {
                    data.Add(confirmed, mine, reverse);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Combinations))]
    [Trait("AC", "FEAT-029/BR-4")]
    public void Evaluate_EveryCombination_StateAndDecisionAgree(bool confirmed, Mine mine, Reverse reverse)
    {
        var facts = new MatchContactFacts(Entries(mine), Reversed(reverse));

        var result = MatchContactRules.Evaluate(confirmed ? _confirmed : null, facts, _now, _cooldown);

        var (state, decision) = Expected(confirmed, mine, reverse);
        result.State.ShouldBe(state);
        result.Decision.ShouldBe(decision);
        (result.ReceivedRequestId is not null).ShouldBe(state == MatchContactState.Received);
        (result.AvailableAgainAt is not null).ShouldBe(state == MatchContactState.CoolDown);
    }

    [Fact]
    public void Evaluate_ReceivedState_CarriesTheRequestId()
    {
        var result = MatchContactRules.Evaluate(null, new MatchContactFacts([], Reversed(Reverse.Open)), _now, _cooldown);

        result.ReceivedRequestId.ShouldBe(_reverseId);
    }

    [Fact]
    public void Evaluate_OverdueOpenOnMySide_IsEndedAndStartsTheCooldownFromItsExpiry()
    {
        var result = MatchContactRules.Evaluate(_confirmed, new MatchContactFacts(Entries(Mine.OverdueOpen), []), _now, _cooldown);

        // Expired two days ago, 24 h cool-down has passed: free again.
        result.State.ShouldBe(MatchContactState.Available);
        result.Decision.ShouldBe(MatchContactDecision.Proceed);
    }

    [Fact]
    public void Evaluate_CooldownBoundary_ExactlyTwentyFourHoursIsFree_OneSecondEarlierIsNot()
    {
        var endedAt = _now - _cooldown;
        var atBoundary = new PairEntry(ContactRequestStatus.Declined, endedAt.AddDays(-1), endedAt.AddDays(5), endedAt);
        var secondBefore = new PairEntry(ContactRequestStatus.Declined, endedAt.AddDays(-1), endedAt.AddDays(5), endedAt.AddSeconds(1));

        MatchContactRules.Evaluate(null, new MatchContactFacts([atBoundary], []), _now, _cooldown).State.ShouldBe(MatchContactState.Available);
        var waiting = MatchContactRules.Evaluate(null, new MatchContactFacts([secondBefore], []), _now, _cooldown);
        waiting.State.ShouldBe(MatchContactState.CoolDown);
        waiting.AvailableAgainAt.ShouldBe(endedAt.AddSeconds(1) + _cooldown);
    }

    [Fact]
    public void Evaluate_NullFacts_Throws() =>
        Should.Throw<ArgumentNullException>(() => MatchContactRules.Evaluate(null, null!, _now, _cooldown));
}
