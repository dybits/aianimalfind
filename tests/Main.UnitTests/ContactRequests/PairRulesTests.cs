using Main.Application.ContactRequests;
using Main.Domain.ContactRequests;

namespace Main.UnitTests.ContactRequests;

/// <summary>The rules about repeating a request for the same listing (FEAT-011 T12/T13, BR-3, A3): one pure function.</summary>
public sealed class PairRulesTests
{
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan _cooldown = TimeSpan.FromHours(24);

    private static PairEntry Ended(ContactRequestStatus status, TimeSpan agoClosed) =>
        new(status, _now - agoClosed - TimeSpan.FromDays(1), _now + TimeSpan.FromDays(3), _now - agoClosed);

    [Fact]
    public void NoEarlierRequest_IsFree()
    {
        PairRules.Evaluate([], _now, _cooldown).Outcome.ShouldBe(PairOutcome.Free);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/BR-3")]
    public void AnAcceptedRequest_MeansAlreadyShared_EvenWithOthers()
    {
        var entries = new[] { Ended(ContactRequestStatus.Declined, TimeSpan.FromHours(1)), Ended(ContactRequestStatus.Accepted, TimeSpan.FromDays(40)) };

        PairRules.Evaluate(entries, _now, _cooldown).Outcome.ShouldBe(PairOutcome.AlreadyShared);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/BR-3")]
    public void AnOpenRequest_MeansRequestOpen_WithItsSendingTime()
    {
        var open = new PairEntry(ContactRequestStatus.Open, _now.AddDays(-2), _now.AddDays(5), null);

        var decision = PairRules.Evaluate([open], _now, _cooldown);

        decision.Outcome.ShouldBe(PairOutcome.RequestOpen);
        decision.OpenSentAt.ShouldBe(_now.AddDays(-2));
    }

    [Theory]
    [InlineData(ContactRequestStatus.Declined)]
    [InlineData(ContactRequestStatus.Expired)]
    [InlineData(ContactRequestStatus.Cancelled)]
    [Trait("AC", "FEAT-011/US-1/A3")]
    public void AnEndedRequest_StartsTheSameCooldown_WhateverEndedIt(ContactRequestStatus status)
    {
        var decision = PairRules.Evaluate([Ended(status, TimeSpan.FromHours(23))], _now, _cooldown);

        decision.Outcome.ShouldBe(PairOutcome.CoolDown);
        decision.AvailableAgainAt.ShouldBe(_now.AddHours(1));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/A3")]
    public void TheCooldown_Is23HoursRefused_And25HoursAllowed()
    {
        PairRules.Evaluate([Ended(ContactRequestStatus.Declined, TimeSpan.FromHours(23))], _now, _cooldown).Outcome.ShouldBe(PairOutcome.CoolDown);
        PairRules.Evaluate([Ended(ContactRequestStatus.Declined, TimeSpan.FromHours(25))], _now, _cooldown).Outcome.ShouldBe(PairOutcome.Free);
        PairRules.Evaluate([Ended(ContactRequestStatus.Declined, TimeSpan.FromHours(24))], _now, _cooldown).Outcome.ShouldBe(PairOutcome.Free);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/A3")]
    public void AnOverdueOpenRequest_CountsAsExpired_AndStartsTheCooldownFromItsExpiry()
    {
        var overdue = new PairEntry(ContactRequestStatus.Open, _now.AddDays(-8), _now.AddHours(-2), null);

        var decision = PairRules.Evaluate([overdue], _now, _cooldown);

        decision.Outcome.ShouldBe(PairOutcome.CoolDown);
        decision.AvailableAgainAt.ShouldBe(_now.AddHours(22));
    }

    [Fact]
    public void SeveralEndedRequests_UseTheLatestEnd()
    {
        var entries = new[] { Ended(ContactRequestStatus.Declined, TimeSpan.FromHours(20)), Ended(ContactRequestStatus.Cancelled, TimeSpan.FromHours(2)) };

        PairRules.Evaluate(entries, _now, _cooldown).AvailableAgainAt.ShouldBe(_now.AddHours(22));
    }

    [Fact]
    public void ZeroCooldown_IsNeverACooldown()
    {
        PairRules.Evaluate([Ended(ContactRequestStatus.Declined, TimeSpan.Zero)], _now, TimeSpan.Zero).Outcome.ShouldBe(PairOutcome.Free);
    }
}
