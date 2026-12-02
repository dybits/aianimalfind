using AIAnimalFind.Email;
using Main.Application.Email;
using Main.Application.MatchEmails;
using Main.Domain.Email;
using Main.Domain.Listings;
using Main.Infrastructure.Email;
using Main.Infrastructure.MatchEmails;
using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Application.Email;

/// <summary>The two match e-mail kinds through the renderer and the dispatcher, and the shape of their queries (FEAT-025 T4).</summary>
public sealed class MatchMailTests : IDisposable
{
    private const string Address = "recipient.private@example.org";
    private const string OtherTitle = "Found secret-title cat - OtherPlace";
    private const string Chip = "900123456789012";

    private static readonly Guid _recipient = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _notice = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid _own = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid _other = Guid.Parse("11111111-0000-0000-0000-000000000002");
    private static readonly DateTimeOffset _now = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<IEmailOutboxStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IEmailAddressLookup> _addresses = new(MockBehavior.Strict);
    private readonly Mock<IMatchMailContextLookup> _matches = new(MockBehavior.Strict);
    private readonly Mock<IEmailSender> _sender = new(MockBehavior.Strict);
    private readonly TestMeterFactory _meters = new();
    private readonly List<EmailMessage> _sent = [];
    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public MatchMailTests()
    {
        _addresses.Setup(a => a.FindAddressAsync(_recipient, It.IsAny<CancellationToken>())).ReturnsAsync(Address);
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((message, _) => _sent.Add(message))
            .ReturnsAsync(EmailSendResult.Sent());
        _store.Setup(s => s.CompleteAsync(It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new EmailOutboxSummary(0, null, null));
    }

    public void Dispose()
    {
        _meters.Dispose();
        _db.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MatchMailContext Context() => new(_own, "Lost dog - Zirmunai", ListingType.Found, Species.Cat, "Antakalnis");

    private static PairFacts Facts(Func<PairFacts, PairFacts>? change = null)
    {
        var facts = new PairFacts(new PairKey(_own, _other), true, _recipient, true, true, true, false, true, false, true, true, false, false);
        return change is null ? facts : change(facts);
    }

    private static DueEmail Row(EmailKind kind) =>
        new(1, Guid.Parse("55555555-0000-0000-0000-000000000001"), kind, _recipient, null, null, 0, _now, _now.AddMinutes(15), _notice);

    private static EmailTemplateRenderer Renderer() =>
        new(Options.Create(new EmailSenderOptions { WebBaseUrl = "https://web.example" }));

    private async Task RunAsync(DueEmail row)
    {
        _store.Setup(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([row]);
        var service = new EmailDispatchService(
            _store.Object,
            _addresses.Object,
            new Mock<IEmailContextLookup>(MockBehavior.Strict).Object,
            _matches.Object,
            Renderer(),
            _sender.Object,
            new EmailSendThrottle(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 100, MaxPerHour = 100 })),
            Options.Create(new EmailOptions()),
            new FakeTimeProvider(_now),
            new Main.Application.Observability.MainMetrics(_meters),
            new FakeLogger<EmailDispatchService>());
        await service.RunPassAsync(Ct);
    }

    // ---- renderer ----

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public void Renderer_ChipMail_ContainsNoAddressChipNameCoordinatesPhotoOrOtherTitle()
    {
        var message = Renderer().Render(Row(EmailKind.MatchChip), Address, null, null, Context());

        message.Subject.ShouldBe(EmailTemplateRenderer.MatchChipSubject);
        message.ReplyTo.ShouldBeNull();
        foreach (var body in new[] { message.Text!, message.Html! })
        {
            body.ShouldContain("Lost dog - Zirmunai");
            body.ShouldContain("found cat listing, around Antakalnis");
            body.ShouldContain("https://web.example/listings/" + _own.ToString("D"));
            body.ShouldNotContain(OtherTitle);
            body.ShouldNotContain(Chip);
            body.ShouldNotContain(_other.ToString("D"));
            body.ShouldNotContain(_other.ToString("N"));
            body.ShouldNotContain(Address);
            body.ShouldNotContain("<img");
            body.ShouldNotContain("stop");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public void Renderer_AiMail_HasTheStopLink_TheMayBeWrongLine_AndNoScoreDigits()
    {
        var message = Renderer().Render(Row(EmailKind.MatchAi), Address, null, null, Context());

        message.Subject.ShouldBe(EmailTemplateRenderer.MatchAiSubject);
        message.Text!.ShouldContain("It can be wrong");
        message.Text!.ShouldContain("https://web.example/account/match-emails/stop");
        message.Html!.ShouldContain("https://web.example/account/match-emails/stop");
        message.Text!.ShouldContain("https://web.example/privacy");
        message.Text!.ShouldNotContain("%");
        message.Text!.ShouldNotContain("?");
        message.Text!.ShouldNotContain("token", Case.Insensitive);
        message.Html!.ShouldNotContain("<img");
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public void Renderer_ChipMail_SaysItCannotBeSwitchedOffWhileTheListingIsActive_AndHasNoStopLink()
    {
        var message = Renderer().Render(Row(EmailKind.MatchChip), Address, null, null, Context());

        message.Text!.ShouldContain("cannot be switched off while your listing is active");
        message.Text!.ShouldNotContain("account/match-emails/stop");
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public void Renderer_TitleWithMarkupOrControlCharacters_IsCleanedAndEncoded()
    {
        var context = Context() with { OwnTitle = "Lost <b>dog</b>\r\nBcc: x@y.z" };

        var message = Renderer().Render(Row(EmailKind.MatchAi), Address, null, null, context);

        message.Html!.ShouldNotContain("<b>");
        message.Html!.ShouldContain("&lt;b&gt;");
        message.Text!.ShouldNotContain("\r\nBcc:");
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public void Renderer_MatchKindWithoutContext_Throws() =>
        Should.Throw<ArgumentException>(() => Renderer().Render(Row(EmailKind.MatchChip), Address, null, null));

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public void MatchMailContext_HasNoMemberForTheOtherTitleChipCoordinatesOrScore()
    {
        var names = typeof(MatchMailContext).GetProperties().Select(property => property.Name).ToList();

        names.ShouldBe(["ListingId", "OwnTitle", "CounterpartType", "CounterpartSpecies", "AreaText"]);
    }

    // ---- the counterpart area is another person's free text (security S-1)

    private static string[] RenderedTexts(string area)
    {
        var message = Renderer().Render(Row(EmailKind.MatchAi), Address, null, null, Context() with { AreaText = area });
        return [message.Text!, message.Html!];
    }

    [Theory]
    [Trait("AC", "FEAT-025/NFR-Security")]
    [InlineData("Vilnius, https://pets-refund.example/claim")]
    [InlineData("Vilnius, www.pets-refund.example")]
    [InlineData("Vilnius, pets-refund.example")]
    [InlineData("Vilnius, reward@pets-refund.example")]
    [InlineData("Vilnius, call 370 612 34567")]
    [InlineData("Vilnius, +370-612-34567")]
    public void Area_ThatLooksLikeALinkDomainAddressOrPhone_IsDroppedAndTheMailSaysNearby(string area)
    {
        foreach (var body in RenderedTexts(area))
        {
            body.ShouldContain("found cat listing nearby");
            body.ShouldNotContain("refund", Case.Insensitive);
            body.ShouldNotContain("612");
            body.ShouldNotContain("around");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Security")]
    public void Area_UsesOnlyTheLastSegment_SoTextBeforeTheLastCommaNeverReachesTheMail()
    {
        foreach (var body in RenderedTexts("Pay now at pets-refund.example, call 555 123 4567, Antakalnis"))
        {
            body.ShouldContain("around Antakalnis");
            body.ShouldNotContain("refund", Case.Insensitive);
            body.ShouldNotContain("4567");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Security")]
    public void Area_LongText_IsCutAtFortyCharacters()
    {
        var long80 = new string('a', 80);

        foreach (var body in RenderedTexts(long80))
        {
            body.ShouldContain("around " + new string('a', 40) + ".");
            body.ShouldNotContain(new string('a', 41));
        }
    }

    [Theory]
    [Trait("AC", "FEAT-025/NFR-Security")]
    [InlineData("Antakalnis", "Antakalnis")]
    [InlineData("Vilnius, Zirmunai", "Zirmunai")]
    [InlineData("Kaunas, Zaliakalnis 2", "Zaliakalnis 2")]
    public void Area_NormalText_IsKept(string area, string expected)
    {
        foreach (var body in RenderedTexts(area))
        {
            body.ShouldContain("found cat listing, around " + expected + ".");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Security")]
    public void Area_Markup_IsStillHtmlEncoded()
    {
        var html = RenderedTexts("Old <b>town</b>")[1];

        html.ShouldNotContain("<b>");
        html.ShouldContain("&lt;b&gt;");
    }

    // ---- dispatcher ----

    [Theory]
    [Trait("AC", "FEAT-025/US-1")]
    [InlineData(EmailKind.MatchChip)]
    [InlineData(EmailKind.MatchAi)]
    public async Task Dispatch_EligibleMatchMail_IsSentOnce_AndTheRowIsRemoved(EmailKind kind)
    {
        _matches.Setup(m => m.FindAsync(_notice, It.IsAny<CancellationToken>())).ReturnsAsync(new MatchMailLookup(Context(), Facts()));

        await RunAsync(Row(kind));

        _sent.Count.ShouldBe(1);
        _sent[0].To.ShouldBe(Address);
        _store.Verify(s => s.CompleteAsync(1, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    public static TheoryData<string, EmailKind> DropRows() => new()
    {
        { "listing-ended", EmailKind.MatchChip },
        { "listing-ended", EmailKind.MatchAi },
        { "opted-out", EmailKind.MatchAi },
        { "dismissed", EmailKind.MatchAi },
        { "unverified", EmailKind.MatchChip },
        { "author-erased", EmailKind.MatchAi },
        { "match-ended", EmailKind.MatchChip },
    };

    [Theory]
    [MemberData(nameof(DropRows))]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task Dispatch_MatchMailThatNoLongerFits_IsDroppedWithoutSending(string reason, EmailKind kind)
    {
        var facts = reason switch
        {
            "listing-ended" => Facts(f => f with { ListingLive = false }),
            "opted-out" => Facts(f => f with { AiOptedIn = false }),
            "dismissed" => Facts(f => f with { Dismissed = true }),
            "unverified" => Facts(f => f with { RecipientVerified = false }),
            "author-erased" => Facts(f => f with { RecipientErased = true }),
            _ => Facts(),
        };
        _matches.Setup(m => m.FindAsync(_notice, It.IsAny<CancellationToken>()))
            .ReturnsAsync(reason == "match-ended" ? null : new MatchMailLookup(Context(), facts));

        await RunAsync(Row(kind));

        _sent.ShouldBeEmpty();
        _store.Verify(s => s.CompleteAsync(1, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task Dispatch_ChipMail_IgnoresTheOptOutAndTheDismissalAtSendTime()
    {
        _matches.Setup(m => m.FindAsync(_notice, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MatchMailLookup(Context(), Facts(f => f with { AiOptedIn = false, Dismissed = true, ChipHold = true })));

        await RunAsync(Row(EmailKind.MatchChip));

        _sent.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task Dispatch_RecipientErased_DropsWithoutSending()
    {
        _addresses.Setup(a => a.FindAddressAsync(_recipient, It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);

        await RunAsync(Row(EmailKind.MatchAi));

        _sent.ShouldBeEmpty();
        _matches.Verify(m => m.FindAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task Dispatch_MatchRowWithoutANoticeId_IsDropped()
    {
        await RunAsync(Row(EmailKind.MatchAi) with { MatchNoticeId = null });

        _sent.ShouldBeEmpty();
    }

    // ---- query shape ----

    [Fact]
    [Trait("AC", "FEAT-025/BR-12")]
    public void Due_OrdersContactAcceptedThenContactKindsThenChipThenAiThenRetention()
    {
        var sql = new EfEmailOutboxStore(_db).Due(_now, 5).ToQueryString();

        var order = sql[sql.IndexOf("ORDER BY", StringComparison.Ordinal)..];
        order.ShouldContain("[Kind] = CAST(2 AS tinyint) THEN 0");
        order.ShouldContain("[Kind] = CAST(50 AS tinyint) THEN 2");
        order.ShouldContain("[Kind] = CAST(51 AS tinyint) THEN 3");
        order.ShouldContain("[Kind] = CAST(60 AS tinyint) THEN 4");
        order.ShouldContain("ELSE 1");
        sql.ShouldContain("[MatchNoticeId]");
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public void MatchContext_ReadsPublicColumnsOfTwoListingsOnly()
    {
        var sql = new EfMatchMailContextLookup(_db, new Mock<IMatchEligibilityQueries>().Object).ContextQuery(new PairKey(_own, _other)).ToQueryString();

        sql.ShouldContain("[Title]");
        sql.ShouldContain("[AreaText]");
        foreach (var forbidden in new[] { "ChipNumber", "Location", "PublicLocation", "AuthorId", "Description", "Photos" })
        {
            sql.ShouldNotContain(forbidden);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public void Facts_QueriesProjectIdsAndFlagsOnly()
    {
        var queries = new EfMatchEligibilityQueries(_db, new Mock<Main.Application.Listings.ChipMatching.IChipMatchQueries>().Object);

        var listings = queries.ListingsQuery([_own, _other]).ToQueryString();
        var authors = queries.AuthorsQuery([_recipient]).ToQueryString();
        var seeds = queries.SeedsQuery(_now, 5).ToQueryString();

        foreach (var sql in new[] { listings, authors, seeds })
        {
            sql.ShouldNotContain("ChipNumber");
            sql.ShouldNotContain("[Location]");
        }

        authors.ShouldNotContain("[Email]");
        seeds.ShouldContain("[ChipMatchSince] >=");
        seeds.ShouldContain("TOP(@");
    }
}
