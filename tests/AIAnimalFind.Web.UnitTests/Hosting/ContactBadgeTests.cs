using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.Extensions.Time.Testing;
using Moq;
using SiteHeader = AIAnimalFind.Web.Components.Layout.SiteHeader;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>The "Contact requests (n)" menu number (T33): 60 seconds in memory per session, nothing for a visitor, no number when Main fails.</summary>
public sealed class ContactBadgeTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 28, 10, 0, 0, TimeSpan.Zero));
    private readonly Mock<IMainApiClient> _main = new();
    private readonly ContactBadgeCache _cache;
    private readonly ContactBadge _badge;

    public ContactBadgeTests()
    {
        _cache = new ContactBadgeCache(_time);
        _badge = new ContactBadge(_main.Object, _cache);
    }

    private static CancellationToken Cancel => Xunit.TestContext.Current.CancellationToken;

    private static ClaimsPrincipal Person(string sid = "sid-one") =>
        new(new ClaimsIdentity([new Claim("sub", "3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10"), new Claim("sid", sid)], SessionCookie.Scheme));

    private void Summary(int receivedOpen) =>
        _main.Setup(m => m.GetContactSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactSummaryWire>.Success(new ContactSummaryWire { ReceivedOpen = receivedOpen }));

    private void SummaryFails() =>
        _main.Setup(m => m.GetContactSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactSummaryWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));

    private void VerifyCalls(Times times) => _main.Verify(m => m.GetContactSummaryAsync(It.IsAny<CancellationToken>()), times);

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S10")]
    public async Task Visitor_GetsNothing_AndMainIsNeverAsked()
    {
        (await _badge.GetReceivedOpenAsync(new ClaimsPrincipal(new ClaimsIdentity()), Cancel)).ShouldBeNull();

        VerifyCalls(Times.Never());
    }

    [Fact]
    public async Task SignedIn_AsksMainOnce_AndKeepsTheNumberFor60Seconds()
    {
        Summary(3);

        (await _badge.GetReceivedOpenAsync(Person(), Cancel)).ShouldBe(3);
        _time.Advance(TimeSpan.FromSeconds(59));
        Summary(7);
        (await _badge.GetReceivedOpenAsync(Person(), Cancel)).ShouldBe(3);

        VerifyCalls(Times.Once());
    }

    [Fact]
    public async Task AfterTheMinute_AsksMainAgain()
    {
        Summary(3);
        await _badge.GetReceivedOpenAsync(Person(), Cancel);

        _time.Advance(TimeSpan.FromSeconds(60));
        Summary(7);

        (await _badge.GetReceivedOpenAsync(Person(), Cancel)).ShouldBe(7);
        VerifyCalls(Times.Exactly(2));
    }

    [Fact]
    public async Task EachSession_HasItsOwnNumber()
    {
        Summary(3);
        await _badge.GetReceivedOpenAsync(Person("sid-one"), Cancel);
        Summary(9);

        (await _badge.GetReceivedOpenAsync(Person("sid-two"), Cancel)).ShouldBe(9);
        (await _badge.GetReceivedOpenAsync(Person("sid-one"), Cancel)).ShouldBe(3);
    }

    [Fact]
    public async Task Failure_GivesNoNumber_AndIsNotAskedAgainWithinTheMinute()
    {
        SummaryFails();

        (await _badge.GetReceivedOpenAsync(Person(), Cancel)).ShouldBeNull();
        (await _badge.GetReceivedOpenAsync(Person(), Cancel)).ShouldBeNull();

        VerifyCalls(Times.Once());
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public async Task SleepingMain_GivesNoNumber_IsNotStored_AndTheNextPageAsksAgain()
    {
        _main.Setup(m => m.GetContactSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactSummaryWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Waking)));

        (await _badge.GetReceivedOpenAsync(Person(), Cancel)).ShouldBeNull();
        _cache.Count.ShouldBe(0);
        Summary(4);
        (await _badge.GetReceivedOpenAsync(Person(), Cancel)).ShouldBe(4);

        VerifyCalls(Times.Exactly(2));
    }

    [Fact]
    public async Task Invalidate_MakesTheNextPageAskAgain()
    {
        Summary(2);
        await _badge.GetReceivedOpenAsync(Person(), Cancel);

        _badge.Invalidate(Person());
        Summary(1);

        (await _badge.GetReceivedOpenAsync(Person(), Cancel)).ShouldBe(1);
    }

    [Fact]
    public async Task ANegativeNumber_IsShownAsZero()
    {
        Summary(-4);

        (await _badge.GetReceivedOpenAsync(Person(), Cancel)).ShouldBe(0);
    }

    [Fact]
    public void Cache_IsBounded_SweepsExpiredEntriesFirst_ThenStartsOver()
    {
        for (var i = 0; i < ContactBadgeCache.MaxEntries; i++)
        {
            _cache.Set($"sid-{i}", 1);
        }

        _cache.Count.ShouldBe(ContactBadgeCache.MaxEntries);
        _time.Advance(TimeSpan.FromSeconds(61));
        _cache.Set("fresh", 2);
        _cache.Count.ShouldBe(1);

        for (var i = 0; i < ContactBadgeCache.MaxEntries; i++)
        {
            _cache.Set($"live-{i}", 1);
        }

        _cache.Set("one-more", 5);
        _cache.Count.ShouldBeLessThanOrEqualTo(ContactBadgeCache.MaxEntries);
        _cache.TryGet("one-more", out var count).ShouldBeTrue();
        count.ShouldBe(5);
    }

    [Fact]
    public async Task NoSessionId_IsNotCached()
    {
        Summary(3);
        var person = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "x")], SessionCookie.Scheme));

        await _badge.GetReceivedOpenAsync(person, Cancel);
        await _badge.GetReceivedOpenAsync(person, Cancel);

        VerifyCalls(Times.Exactly(2));
        _cache.Count.ShouldBe(0);
    }
}

/// <summary>The menu entry in the header (T33).</summary>
public sealed class ContactMenuEntryTests : WebTestContext
{
    [Fact]
    [Trait("AC", "FEAT-011/US-2/S10")]
    public void SignedIn_ShowsContactRequestsWithTheNumber()
    {
        Badge.Waiting = 3;

        var cut = Render<SiteHeader>(p => p.AddCascadingValue(State(User())));

        cut.Find("a[data-contact-link]").TextContent.ShouldBe("Contact requests (3)");
        cut.Find("a[data-contact-link]").GetAttribute("href").ShouldBe("/my/contact-requests");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void SignedIn_WithNoWaitingRequests_ShowsNoNumber(int? waiting)
    {
        Badge.Waiting = waiting;

        Render<SiteHeader>(p => p.AddCascadingValue(State(User()))).Find("a[data-contact-link]").TextContent.ShouldBe("Contact requests");
    }

    [Fact]
    public void Visitor_SeesNoContactEntry_AndNothingIsAsked()
    {
        var cut = Render<SiteHeader>(p => p.AddCascadingValue(State(Anonymous())));

        cut.FindAll("a[data-contact-link]").ShouldBeEmpty();
        Badge.Asked.ShouldBe(0);
    }
}
