using AIAnimalFind.Web.Main;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>FEAT-038 QA: odd pages that must never produce a false number.</summary>
public sealed class AccountOverviewQaGapTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static MyListingWire Listing(string status = "Active", int matches = 0) =>
        new() { Id = Guid.NewGuid(), Title = "Cat", Status = status, NewMatchCount = matches, CreatedAt = _now };

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void EmptyPage_ButTotalAbove0_IsNotACompleteZero()
    {
        var result = AccountOverview.Build(new MyListingsWire { Items = [], Page = 1, PageSize = 50, Total = 5 }, null, _now);

        result.OnBoard!.Count.ShouldBe(0);
        result.OnBoard.IsComplete.ShouldBeFalse();
        result.NoListings.ShouldBeFalse();
        result.HasAny.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void UnknownOrWrongCaseStatus_IsNotActive()
    {
        var result = AccountOverview.Build(new MyListingsWire { Items = [Listing("active", 2), Listing("Draft", 3), Listing("")], Page = 1, PageSize = 50, Total = 3 }, null, _now);

        result.OnBoard!.Count.ShouldBe(0);
        result.Matches!.Sum.ShouldBe(0);
        result.NoActive.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void NegativeMatchCount_IsIgnored()
    {
        var result = AccountOverview.Build(new MyListingsWire { Items = [Listing(matches: -4)], Page = 1, PageSize = 50, Total = 1 }, null, _now);

        result.Matches!.Sum.ShouldBe(0);
        result.Matches.FirstTitle.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void OpenRequestWithoutDeadline_CountsButGivesNoDate()
    {
        var page = new ContactRequestPageWire { Items = [new ContactRequestItemWire { Id = Guid.NewGuid(), Status = "Open", ExpiresAt = null }], Page = 1, PageSize = 20, Total = 1 };

        var result = AccountOverview.Build(null, page, _now);

        result.Requests!.Count.ShouldBe(1);
        result.Requests.EarliestDeadline.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void EarliestDeadline_IsTheMinimum_WhateverTheOrder()
    {
        var items = Enumerable.Range(0, 3).Select(i => i switch { 0 => 5, 1 => 1, _ => 9 }).Select(d => new ContactRequestItemWire { Id = Guid.NewGuid(), Status = "Open", ExpiresAt = _now.AddDays(d) }).ToList();

        var result = AccountOverview.Build(null, new ContactRequestPageWire { Items = items, Page = 1, PageSize = 20, Total = 3 }, _now);

        result.Requests!.EarliestDeadline.ShouldBe(_now.AddDays(1));
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void DeadlineExactlyNow_IsEnded()
    {
        var page = new ContactRequestPageWire { Items = [new ContactRequestItemWire { Id = Guid.NewGuid(), Status = "Open", ExpiresAt = _now }], Page = 1, PageSize = 20, Total = 1 };

        AccountOverview.Build(null, page, _now).Requests!.Count.ShouldBe(0);
    }
}
