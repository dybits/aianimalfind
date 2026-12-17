using Auth.Infrastructure.Identity;
using Auth.Infrastructure.UnverifiedRemoval;

namespace Auth.UnitTests.UnverifiedRemoval;

/// <summary>The one rule of the automatic removal (FEAT-040, ADR-0043): who is a candidate, when a candidate is due, the moment of a registration.</summary>
public sealed class UnverifiedRemovalRuleTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static AppUser User(bool confirmed = false, bool password = true, bool kept = false) => new()
    {
        EmailConfirmed = confirmed,
        PasswordHash = password ? "hash" : null,
        RemovalKept = kept,
    };

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S1")]
    public void APasswordAccountWithAnUnconfirmedAddressAndNoRole_IsACandidate()
    {
        UnverifiedRemovalRule.IsCandidate(User(), 0, []).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S5")]
    public void AnAccountWithOnlyTheUserRole_IsACandidate()
    {
        UnverifiedRemovalRule.IsCandidate(User(), 0, [RoleNames.User]).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S5")]
    public void ConfirmedAddress_IsNoCandidate()
    {
        UnverifiedRemovalRule.IsCandidate(User(confirmed: true), 0, [RoleNames.User]).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S5")]
    public void NoPassword_IsNoCandidate()
    {
        UnverifiedRemovalRule.IsCandidate(User(password: false), 0, [RoleNames.User]).ShouldBeFalse();
        UnverifiedRemovalRule.IsCandidate(new AppUser { PasswordHash = string.Empty }, 0, []).ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S5")]
    [InlineData(1)]
    [InlineData(2)]
    public void AnExternalLogin_IsNoCandidate(int logins)
    {
        UnverifiedRemovalRule.IsCandidate(User(), logins, [RoleNames.User]).ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S5")]
    [InlineData("Moderator")]
    [InlineData("Admin")]
    [InlineData("user")]
    [InlineData("SomethingNew")]
    public void AnyRoleButUser_IsNoCandidate_AlsoNextToUser(string role)
    {
        UnverifiedRemovalRule.IsCandidate(User(), 0, [role]).ShouldBeFalse();
        UnverifiedRemovalRule.IsCandidate(User(), 0, [RoleNames.User, role]).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S5")]
    public void ModeratorAndAdminTogether_IsNoCandidate()
    {
        UnverifiedRemovalRule.IsCandidate(User(), 0, [RoleNames.Moderator, RoleNames.Admin]).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public void ARemovalKeptAccount_IsNoCandidate()
    {
        UnverifiedRemovalRule.IsCandidate(User(kept: true), 0, [RoleNames.User]).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S5")]
    public void EveryConditionAloneMakesANonCandidate_AndNoneOfThemIsRedundant()
    {
        // The plain facts: confirmed, password, logins, roles, kept. One deviation at a time.
        UnverifiedRemovalRule.IsCandidate(false, true, 0, [], false).ShouldBeTrue();
        UnverifiedRemovalRule.IsCandidate(true, true, 0, [], false).ShouldBeFalse();
        UnverifiedRemovalRule.IsCandidate(false, false, 0, [], false).ShouldBeFalse();
        UnverifiedRemovalRule.IsCandidate(false, true, 1, [], false).ShouldBeFalse();
        UnverifiedRemovalRule.IsCandidate(false, true, 0, [RoleNames.Moderator], false).ShouldBeFalse();
        UnverifiedRemovalRule.IsCandidate(false, true, 0, [], true).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S1")]
    public void IsDue_AtTheMoment_IsDue_OneTickBeforeIsNot_OneTickAfterIs()
    {
        UnverifiedRemovalRule.IsDue(true, _now, _now).ShouldBeTrue();
        UnverifiedRemovalRule.IsDue(true, _now + TimeSpan.FromTicks(1), _now).ShouldBeFalse();
        UnverifiedRemovalRule.IsDue(true, _now - TimeSpan.FromTicks(1), _now).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S2")]
    public void SixDaysTwentyThreeHoursAfterRegistering_IsNotDue_EightDaysIs()
    {
        var created = _now - TimeSpan.FromDays(6) - TimeSpan.FromHours(23);
        var due = UnverifiedRemovalRule.DueAtFor(created, TimeSpan.FromDays(7));

        UnverifiedRemovalRule.IsDue(true, due, _now).ShouldBeFalse();
        UnverifiedRemovalRule.IsDue(true, UnverifiedRemovalRule.DueAtFor(_now - TimeSpan.FromDays(8), TimeSpan.FromDays(7)), _now).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-5/S1")]
    public void ANullMoment_IsNeverDue_WhateverTheTime()
    {
        UnverifiedRemovalRule.IsDue(true, null, DateTimeOffset.MaxValue).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S5")]
    public void ANonCandidate_IsNeverDue_EvenWithAPastMoment()
    {
        UnverifiedRemovalRule.IsDue(false, _now - TimeSpan.FromDays(400), _now).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-5/S3")]
    public void DueAtFor_IsTheRegistrationTimePlusThePeriod()
    {
        var created = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

        UnverifiedRemovalRule.DueAtFor(created, TimeSpan.FromDays(7)).ShouldBe(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    }
}
