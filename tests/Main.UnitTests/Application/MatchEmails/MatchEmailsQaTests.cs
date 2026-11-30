using AIAnimalFind.Email;
using Main.Application.Email;
using Main.Application.MatchEmails;
using Main.Domain.Email;
using Main.Domain.Listings;
using Main.Domain.MatchNotices;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Application.MatchEmails;

/// <summary>QA additions for FEAT-025: boundary and interaction cases around the daily cap, the hourly limit, the opt-out and the mail text.</summary>
public sealed class MatchEmailsQaTests
{
    private static readonly Guid _a = MatchWorld.Listing(1);
    private static readonly Guid _b = MatchWorld.Listing(2);
    private static readonly Guid _c = MatchWorld.Listing(3);
    private static readonly Guid _d = MatchWorld.Listing(4);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MatchNotice Add(MatchWorld world, MatchNoticeSource source, Guid listing, Guid counterpart, int? percent = 90, DateTimeOffset? detected = null)
    {
        var notice = MatchNotice.DetectedPending(world.Ids.NewId(), listing, counterpart, FakeEligibilityQueries.AuthorOf(listing), source, source == MatchNoticeSource.Ai ? percent : null, detected ?? MatchWorld.Start);
        world.Store.Add(notice);
        return notice;
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1/S4")]
    [Trait("AC", "FEAT-025/BR-4")]
    public async Task Queue_ChipMailsQueuedToday_DoNotUseUpTheAiDailyCap()
    {
        using var world = new MatchWorld(new MatchEmailOptions { AiDailyCapPerRecipient = 3, MaxMatchMailsQueuedPerHour = 8 });
        for (var i = 0; i < 3; i++)
        {
            Add(world, MatchNoticeSource.Chip, _a, MatchWorld.Listing(50 + i));
        }

        for (var i = 0; i < 3; i++)
        {
            Add(world, MatchNoticeSource.Ai, _a, MatchWorld.Listing(60 + i));
        }

        var result = await world.Queue.RunAsync(Ct);

        result.Queued.ShouldBe(6);
        world.Outbox.Match.Count(m => m.Kind == EmailKind.MatchAi).ShouldBe(3);
        world.Outbox.Match.Count(m => m.Kind == EmailKind.MatchChip).ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2/S4")]
    public async Task Queue_CapResetsAtUtcMidnightExactly_NotOneSecondBefore()
    {
        using var world = new MatchWorld(new MatchEmailOptions { AiDailyCapPerRecipient = 1, MaxMatchMailsQueuedPerHour = 8 });
        var first = Add(world, MatchNoticeSource.Ai, _a, _b, detected: MatchWorld.Start.AddMinutes(-10));
        var second = Add(world, MatchNoticeSource.Ai, _a, _c);
        await world.Queue.RunAsync(Ct);
        first.State.ShouldBe(MatchNoticeState.Queued);
        second.State.ShouldBe(MatchNoticeState.Pending);

        world.Time.Advance(TimeSpan.FromHours(12) - TimeSpan.FromSeconds(1));
        await world.Queue.RunAsync(Ct);
        second.State.ShouldBe(MatchNoticeState.Pending);

        world.Time.Advance(TimeSpan.FromSeconds(1));
        await world.Queue.RunAsync(Ct);
        second.State.ShouldBe(MatchNoticeState.Queued);
    }

    [Fact]
    [Trait("AC", "FEAT-025/BR-12")]
    public async Task Queue_DefaultHourlyLimitIsFour_TheFifthWaitsAnHour_AndNothingIsLost()
    {
        using var world = new MatchWorld();
        for (var i = 0; i < 5; i++)
        {
            Add(world, MatchNoticeSource.Chip, MatchWorld.Listing(70 + i), MatchWorld.Listing(80 + i));
        }

        var first = await world.Queue.RunAsync(Ct);
        first.Queued.ShouldBe(4);
        first.Carried.ShouldBe(1);

        world.Time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        var second = await world.Queue.RunAsync(Ct);

        second.Queued.ShouldBe(1);
        world.Store.Notices.ShouldAllBe(n => n.State == MatchNoticeState.Queued);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3/S2")]
    public async Task Queue_OptedOutPairIsSkipped_AndNotMailedRetroactivelyAfterSwitchingOnAgain()
    {
        using var world = new MatchWorld();
        var notice = Add(world, MatchNoticeSource.Ai, _a, _b);
        world.Queries.Overrides[new PairKey(_a, _b)] = f => f with { AiOptedIn = false };

        await world.Queue.RunAsync(Ct);
        world.Queries.Overrides.Clear();
        var again = await world.Queue.RunAsync(Ct);

        notice.SkipReason.ShouldBe(MatchSkipReason.OptedOut);
        again.Queued.ShouldBe(0);
        world.Outbox.Match.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    [Trait("AC", "FEAT-025/BR-6")]
    public async Task Queue_AiMailForAnUnverifiedRecipient_IsHeld_ThenReleasedWhenVerified()
    {
        using var world = new MatchWorld();
        var notice = Add(world, MatchNoticeSource.Ai, _a, _b);
        world.Queries.Overrides[new PairKey(_a, _b)] = f => f with { RecipientVerified = false };

        var held = await world.Queue.RunAsync(Ct);
        world.Queries.Overrides.Clear();
        var released = await world.Queue.RunAsync(Ct);

        held.Queued.ShouldBe(0);
        released.Queued.ShouldBe(1);
        notice.State.ShouldBe(MatchNoticeState.Queued);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Queue_NoticeOlderThanFourteenDays_ExpiresEvenWhenTheRecipientIsNowVerified()
    {
        using var world = new MatchWorld();
        var notice = Add(world, MatchNoticeSource.Chip, _a, _b, detected: MatchWorld.Start.AddDays(-14).AddMinutes(-1));

        await world.Queue.RunAsync(Ct);

        notice.SkipReason.ShouldBe(MatchSkipReason.Expired);
        world.Outbox.Match.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2/S5")]
    public async Task Queue_TwoRecipients_EachHasAnOwnDailyCounter()
    {
        using var world = new MatchWorld(new MatchEmailOptions { AiDailyCapPerRecipient = 1, MaxMatchMailsQueuedPerHour = 8 });
        Add(world, MatchNoticeSource.Ai, _a, _c);
        Add(world, MatchNoticeSource.Ai, _a, _d, detected: MatchWorld.Start.AddMinutes(1));
        Add(world, MatchNoticeSource.Ai, _b, _c);

        var result = await world.Queue.RunAsync(Ct);

        result.Queued.ShouldBe(2);
        world.Outbox.Match.Select(m => m.Recipient).ShouldBe([_a, _b], ignoreOrder: true);
    }
}

/// <summary>QA additions for FEAT-025: the mail text for the other listing type and odd titles.</summary>
public sealed class MatchMailTextQaTests
{
    private static readonly Guid _own = Guid.Parse("11111111-0000-0000-0000-000000000001");

    private static EmailTemplateRenderer Renderer() =>
        new(Options.Create(new EmailSenderOptions { WebBaseUrl = "https://web.example" }));

    private static DueEmail Row(EmailKind kind) =>
        new(1, Guid.Parse("55555555-0000-0000-0000-000000000001"), kind, Guid.NewGuid(), null, null, 0, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, Guid.NewGuid());

    [Theory]
    [Trait("AC", "FEAT-025/BR-2")]
    [InlineData(EmailKind.MatchChip, ListingType.Lost, "lost dog listing")]
    [InlineData(EmailKind.MatchAi, ListingType.Found, "found dog listing")]
    public void Renderer_NamesTheOtherListingTypeAndSpecies(EmailKind kind, ListingType other, string expected)
    {
        var context = new MatchMailContext(_own, "Found dog - Vilnius", other, Species.Dog, "Vilnius centre");

        var message = Renderer().Render(Row(kind), "x@example.org", null, null, context);

        message.Text!.ShouldContain(expected);
        message.Text!.ShouldContain("Vilnius centre");
    }

    [Fact]
    [Trait("AC", "FEAT-025/BR-2")]
    public void Renderer_UnicodeTitleAndArea_AreKept_AndTheHtmlStaysEncoded()
    {
        var context = new MatchMailContext(_own, "Kačiukas Žaibas Жук & <i>x</i>", ListingType.Found, Species.Cat, "Žirmūnai & north");

        var message = Renderer().Render(Row(EmailKind.MatchChip), "x@example.org", null, null, context);

        message.Text!.ShouldContain("Kačiukas Žaibas");
        message.Html!.ShouldContain("Kačiukas Žaibas");
        message.Html!.ShouldNotContain("<i>x</i>");
        message.Html!.ShouldContain("&amp;");
    }

    [Fact]
    [Trait("AC", "FEAT-025/BR-2")]
    public void Renderer_VeryLongTitle_DoesNotBreakTheMail()
    {
        var context = new MatchMailContext(_own, new string('K', 5000), ListingType.Found, Species.Cat, "Area");

        var message = Renderer().Render(Row(EmailKind.MatchAi), "x@example.org", null, null, context);

        message.Subject.ShouldBe(EmailTemplateRenderer.MatchAiSubject);
        message.Text!.ShouldContain("https://web.example/listings/" + _own.ToString("D"));
    }
}
