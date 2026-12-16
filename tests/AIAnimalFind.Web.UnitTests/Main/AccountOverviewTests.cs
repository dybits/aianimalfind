using AIAnimalFind.Web.Main;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>FEAT-038 T1: the numbers of the account page are counted from the page of items and never from <c>Total</c>.</summary>
public sealed class AccountOverviewTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static MyListingWire Listing(string status = "Active", int matches = 0, string title = "Cat", int age = 0, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        Title = title,
        Status = status,
        NewMatchCount = matches,
        CreatedAt = _now.AddDays(-age),
    };

    private static MyListingsWire Listings(IEnumerable<MyListingWire> items, int? total = null)
    {
        var list = items.ToList();
        return new MyListingsWire { Items = list, Page = 1, PageSize = 50, Total = total ?? list.Count };
    }

    private static ContactRequestItemWire Request(string status = "Open", DateTimeOffset? expires = null) => new()
    {
        Id = Guid.NewGuid(),
        Status = status,
        ExpiresAt = expires ?? _now.AddDays(3),
    };

    private static ContactRequestPageWire Requests(IEnumerable<ContactRequestItemWire> items, int? total = null)
    {
        var list = items.ToList();
        return new ContactRequestPageWire { Items = list, Page = 1, PageSize = 20, Total = total ?? list.Count };
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void NoListings_IsKnownAndEmpty()
    {
        var result = AccountOverview.Build(Listings([]), Requests([]), _now);

        result.OnBoard.ShouldBe(new AccountCount(0, true));
        result.NoListings.ShouldBeTrue();
        result.HasAny.ShouldBeFalse();
        result.NoActive.ShouldBeFalse();
        result.Own.ShouldBeEmpty();
        result.Requests.ShouldBe(new AccountRequests(0, true, null));
    }

    [Theory]
    [Trait("AC", "FEAT-038/US-1")]
    [InlineData(3)]
    [InlineData(20)]
    public void ActiveListings_AllOnThePage_AreCompleteAndCounted(int count)
    {
        var result = AccountOverview.Build(Listings(Enumerable.Range(0, count).Select(_ => Listing())), null, _now);

        result.OnBoard.ShouldBe(new AccountCount(count, true));
        result.HasAny.ShouldBeTrue();
        result.Own.Count.ShouldBe(3);
        result.NoListings.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void FullPageOfActive_WithMoreBehind_IsNotComplete_AndTotalIsNeverTheNumber()
    {
        var result = AccountOverview.Build(Listings(Enumerable.Range(0, 50).Select(_ => Listing(matches: 1)), total: 60), null, _now);

        result.OnBoard.ShouldBe(new AccountCount(50, false));
        result.Matches!.IsComplete.ShouldBeFalse();
        result.Matches.Sum.ShouldBe(50);
    }

    [Theory]
    [Trait("AC", "FEAT-038/US-1")]
    [InlineData(50, true)]
    [InlineData(51, false)]
    public void FiftyActiveListings_AreCompleteOnlyWhenTotalIsFifty(int total, bool complete)
    {
        var result = AccountOverview.Build(Listings(Enumerable.Range(0, 50).Select(_ => Listing()), total), null, _now);

        result.OnBoard.ShouldBe(new AccountCount(50, complete));
        result.Matches!.IsComplete.ShouldBe(complete);
    }

    [Theory]
    [Trait("AC", "FEAT-038/US-1")]
    [InlineData(20, true)]
    [InlineData(21, false)]
    public void TwentyOpenRequests_AreCompleteOnlyWhenTotalIsTwenty(int total, bool complete)
    {
        var result = AccountOverview.Build(null, Requests(Enumerable.Range(0, 20).Select(_ => Request()), total), _now);

        result.Requests!.Count.ShouldBe(20);
        result.Requests.IsComplete.ShouldBe(complete);
        (result.Requests.EarliestDeadline is not null).ShouldBe(complete);
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void EndedItemOnThePage_ProvesTheCountComplete_EvenWhenTotalIsLarger()
    {
        var items = new[] { Listing(), Listing(), Listing("Closed") };

        var result = AccountOverview.Build(Listings(items, total: 90), null, _now);

        result.OnBoard.ShouldBe(new AccountCount(2, true));
        result.Matches!.IsComplete.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void OnlyClosedListings_AreNoActive()
    {
        var result = AccountOverview.Build(Listings([Listing("Closed"), Listing("Removed")]), null, _now);

        result.NoActive.ShouldBeTrue();
        result.HasAny.ShouldBeTrue();
        result.NoListings.ShouldBeFalse();
        result.OnBoard.ShouldBe(new AccountCount(0, true));
        result.Own.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void Matches_SumOverSeveralListings_SkipsClosedOnes()
    {
        var items = new[] { Listing(matches: 2, title: "First"), Listing(matches: 0), Listing(matches: 3), Listing("Closed", matches: 9) };

        var result = AccountOverview.Build(Listings(items), null, _now);

        result.Matches.ShouldNotBeNull();
        result.Matches.Sum.ShouldBe(5);
        result.Matches.ListingsWithMatches.ShouldBe(2);
        result.Matches.FirstTitle.ShouldBe("First");
        result.Matches.SingleListingId.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void Matches_OneListing_CarriesItsId()
    {
        var id = Guid.NewGuid();

        var result = AccountOverview.Build(Listings([Listing(), Listing(matches: 1, title: "Rex", id: id)]), null, _now);

        result.Matches!.Sum.ShouldBe(1);
        result.Matches.SingleListingId.ShouldBe(id);
        result.Matches.FirstTitle.ShouldBe("Rex");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void Own_IsTheFirstThreeActive_NewestFirst()
    {
        var items = new[] { Listing(age: 5, title: "old"), Listing("Closed", age: 0), Listing(age: 1, title: "new"), Listing(age: 3, title: "mid"), Listing(age: 9, title: "oldest") };

        var result = AccountOverview.Build(Listings(items), null, _now);

        result.Own.Select(item => item.Title).ShouldBe(["new", "mid", "old"]);
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void Requests_ZeroAndThreeOpen()
    {
        AccountOverview.Build(null, Requests([]), _now).Requests.ShouldBe(new AccountRequests(0, true, null));

        var items = new[] { Request(expires: _now.AddDays(5)), Request(expires: _now.AddDays(2)), Request(expires: _now.AddDays(4)) };
        AccountOverview.Build(null, Requests(items), _now).Requests.ShouldBe(new AccountRequests(3, true, _now.AddDays(2)));
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void Requests_FullPageWithMoreBehind_IsNotComplete_AndHasNoDeadline()
    {
        var result = AccountOverview.Build(null, Requests(Enumerable.Range(0, 20).Select(_ => Request()), total: 35), _now);

        result.Requests.ShouldBe(new AccountRequests(20, false, null));
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void Requests_AnEndedItemOnThePage_ProvesCompleteness()
    {
        var items = new[] { Request(), Request("Accepted"), Request("Expired") };

        var result = AccountOverview.Build(null, Requests(items, total: 40), _now);

        result.Requests!.Count.ShouldBe(1);
        result.Requests.IsComplete.ShouldBeTrue();
        result.Requests.EarliestDeadline.ShouldBe(_now.AddDays(3));
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void Requests_OpenPastItsDeadline_CountsAsEnded()
    {
        var items = new[] { Request(expires: _now.AddMinutes(-1)), Request(expires: _now) };

        var result = AccountOverview.Build(null, Requests(items, total: 30), _now);

        result.Requests.ShouldBe(new AccountRequests(0, true, null));
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void NullInputs_MeanThePartFailed()
    {
        var result = AccountOverview.Build(null, null, _now);

        result.OnBoard.ShouldBeNull();
        result.Matches.ShouldBeNull();
        result.Requests.ShouldBeNull();
        result.Own.ShouldBeEmpty();
        result.HasAny.ShouldBeFalse();
        result.NoListings.ShouldBeFalse();
        result.NoActive.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void NullItems_AreTreatedAsEmpty()
    {
        var result = AccountOverview.Build(new MyListingsWire { Items = null, Total = 0 }, new ContactRequestPageWire { Items = null }, _now);

        result.OnBoard.ShouldBe(new AccountCount(0, true));
        result.Requests.ShouldBe(new AccountRequests(0, true, null));
    }
}
