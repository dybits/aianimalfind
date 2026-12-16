using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>FEAT-035 QA round: edge cases the slices left open (blank descriptions, photo numbers with five photos, empty and odd match lists, the counter on create and edit).</summary>
public sealed class ListingRedesignQaGapTests : WebTestContext
{
    private static readonly Guid _id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _chip = Guid.Parse("c7a1e3f2-5b94-4d08-a6c1-9e2d4f8b0a37");
    private static readonly Guid _ai1 = Guid.Parse("d1000000-0000-4000-8000-000000000001");
    private static readonly Guid _ai2 = Guid.Parse("d2000000-0000-4000-8000-000000000002");
    private static readonly Guid[] _photos = [.. Enumerable.Range(1, 5).Select(i => Guid.Parse($"a{i}000000-0000-4000-8000-00000000000{i}"))];

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new() { User = VerifiedUser() };

    public ListingRedesignQaGapTests()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero));
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        Services.AddSingleton<TimeProvider>(time);
        Services.AddSingleton(new ListingInputValidator(time));
        _http.RequestServices = new ServiceCollection().BuildServiceProvider();
        MainClientDefaults.NoMatches(_main);
        _main.Setup(m => m.GetContactEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Success(new ContactEligibilityWire { State = "Available" }));
    }

    private static ListingDetailsWire Listing(string type = "Lost", string? description = "Friendly", bool author = false, int photos = 5) => new()
    {
        Id = _id,
        Title = type + " cat - Antakalnis",
        Type = type,
        Species = "Cat",
        Status = "Active",
        AreaText = "Vilnius, Antakalnis",
        ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
        OccurredOn = new DateOnly(2026, 10, 14),
        Description = description,
        Photos = [.. _photos.Take(photos).Select((p, i) => new PhotoWire(p, i))],
        Viewer = new ViewerWire(author, false),
        ExactLocation = author ? new ExactLocationWire(54.723412, 25.332198) : null,
        Version = author ? "AAAAAAAAB9E=" : null,
    };

    private static MatchCardWire Card(Guid id, string kind, int score, bool photo = true) => new()
    {
        ListingId = id,
        Kind = kind,
        Title = "Found cat - " + id.ToString("N")[..4],
        Type = "Found",
        Species = "Cat",
        OccurredOn = new DateOnly(2026, 10, 15),
        AreaText = "Vilnius",
        ThumbnailPhotoId = photo ? Guid.Parse("b4e0f2d5-8c63-4a19-9f74-2d1e6b0c3f58") : null,
        ScorePercent = score,
        DistanceBand = "From1To5Km",
        DaysApart = 1,
        Reasons = [kind == "Chip" ? "SameMicrochip" : "SameSpecies"],
        Contact = new MatchContactWire { State = "Available" },
    };

    private IRenderedComponent<ListingDetails> Render(ListingDetailsWire listing, string query = "", bool signedIn = false)
    {
        _main.Setup(m => m.GetListingAsync(_id, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(listing));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_id:D}{query}");
        return Render<ListingDetails>(p => p.Add(c => c.Id, _id).AddCascadingValue(_http).AddCascadingValue(State(signedIn ? User() : Anonymous())));
    }

    private void Matches(ListingMatchesWire wire) =>
        _main.Setup(m => m.GetMatchesAsync(_id, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingMatchesWire>.Success(wire));

    // ---- description

    [Theory]
    [Trait("AC", "FEAT-035/US-2")]
    [InlineData("   ")]
    [InlineData("\n")]
    [InlineData("\n \n\t\n ")]
    [InlineData("")]
    public void BlankDescription_IsNoDescription_VisitorGetsNoNote_OwnerGetsTheHint(string text)
    {
        Render(Listing(description: text)).FindAll("section[aria-label=Description]").ShouldBeEmpty();

        var owner = Render(Listing(description: text, author: true), signedIn: true);
        owner.Find("section[data-no-description] p.description").TextContent.ShouldBe(UiText.OwnerNoDescriptionHint);
        owner.FindAll("details.note-more").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-2")]
    [InlineData("Lost")]
    [InlineData("Found")]
    public void OwnerHint_FitsLostAndFoundAlike_NoWordsAboutMyPet(string type)
    {
        var owner = Render(Listing(type, description: null, author: true), signedIn: true);

        var hint = owner.Find("[data-no-description] p").TextContent;
        hint.ShouldBe(UiText.OwnerNoDescriptionHint);
        hint.ToLowerInvariant().ShouldNotContain("your pet");
        hint.ToLowerInvariant().ShouldNotContain("your cat");
        hint.ToLowerInvariant().ShouldNotContain("your dog");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-2")]
    public void Description_WithUnicodeAndLineBreaks_IsKeptAsText_AndCollapsesWhenTooLongForTheNote()
    {
        var text = "Мурка 🐈 – šuo, ąčęėįšųūž\nSecond line";
        var cut = Render(Listing(description: text));

        cut.Find("p.description").TextContent.ShouldBe(text);
        cut.FindAll("details.note-more").ShouldBeEmpty();

        // 2000 characters with no space at all: collapsed, and the whole text is in the page (the collapse is CSS, not a cut).
        var wall = Render(Listing(description: new string('x', 2000)));
        wall.FindAll("details.note-more").Count.ShouldBe(1);
        wall.Find("p.description").TextContent.Length.ShouldBe(2000);
    }

    // ---- photo numbers with five photos

    [Theory]
    [Trait("AC", "FEAT-035/US-1")]
    [InlineData("?photo=1", 1)]
    [InlineData("?photo=4", 4)]
    [InlineData("?photo=5", 5)]
    [InlineData("?photo=6", 1)]
    [InlineData("?photo=9", 1)]
    [InlineData("?photo=0", 1)]
    [InlineData("?photo=-3", 1)]
    [InlineData("?photo=abc", 1)]
    [InlineData("?photo=2147483648", 1)]
    [InlineData("?photo=3&photo=9", 3)]
    public void FivePhotos_ThePhotoNumberOutOfRangeMeansTheFirst_AndTheOtherFourStayAsSmallPrints(string query, int expected)
    {
        var cut = Render(Listing(photos: 5), query);

        cut.Find("a.print-big").GetAttribute("href").ShouldBe($"/listing-photos/{_id:D}/{_photos[expected - 1]:D}/full");
        cut.FindAll("a.print-small").Count.ShouldBe(4);
        cut.FindAll("a.print-small").Select(a => a.GetAttribute("href"))
            .ShouldBe(Enumerable.Range(1, 5).Where(n => n != expected).Select(n => $"/listings/{_id:D}?photo={n}"));
    }

    // ---- matches: odd lists

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void AllMatchesDismissed_ShowsTheEmptyState_AndTheListToPutThemBack()
    {
        Matches(new ListingMatchesWire
        {
            AnalysisState = "Analysed",
            ChipItems = [],
            Items = [],
            DismissedItems = [Card(_ai1, "Vector", 98), Card(_ai2, "Vector", 60)],
        });

        var cut = Render(Listing(author: true), signedIn: true);

        cut.FindAll(".nm-top, .nm-card").ShouldBeEmpty();
        cut.FindAll("[data-no-matches]").Count.ShouldBe(1);
        cut.Find("details.nm-out summary").TextContent.ShouldBe("Not the same animal (2)");
        cut.FindAll("[data-dismissed-item] button[type=submit]").Select(b => b.TextContent).ShouldBe(["Put back", "Put back"]);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void ChipMatchOnTop_WithOnlyDismissedAiMatches_HasNoAiGroup_AndTheDismissedList()
    {
        Matches(new ListingMatchesWire
        {
            AnalysisState = "Analysed",
            ChipItems = [Card(_chip, "Chip", 100)],
            Items = [],
            DismissedItems = [Card(_ai1, "Vector", 91)],
        });

        var cut = Render(Listing(author: true), signedIn: true);

        cut.FindAll("[data-chip-matches] .nm-top").Count.ShouldBe(1);
        cut.FindAll("[data-ai-matches]").ShouldBeEmpty();
        cut.FindAll("[data-no-matches]").ShouldBeEmpty();
        cut.FindAll("[data-dismissed-item]").Count.ShouldBe(1);
        cut.Find("[data-dismissed-item] a").GetAttribute("href").ShouldBe($"/listings/{_ai1:D}");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void DismissedCounterpartWithoutAPhoto_GetsThePlaceholder_NotABrokenImage()
    {
        Matches(new ListingMatchesWire
        {
            AnalysisState = "Analysed",
            ChipItems = [],
            Items = [Card(_ai2, "Vector", 80)],
            DismissedItems = [Card(_ai1, "Vector", 98, photo: false)],
        });

        var cut = Render(Listing(author: true), signedIn: true);

        var row = cut.Find("[data-dismissed-item]");
        row.QuerySelectorAll("img").ShouldBeEmpty();
        row.QuerySelector("span.no-photo")!.GetAttribute("aria-hidden").ShouldBe("true");
        row.QuerySelector("a")!.TextContent.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public void JustDismissedWithoutAPhoto_ShowsTheNoticeWithUndo_AndNoImage()
    {
        Matches(new ListingMatchesWire
        {
            AnalysisState = "Analysed",
            ChipItems = [],
            Items = [Card(_ai2, "Vector", 80)],
            DismissedItems = [Card(_ai1, "Vector", 98, photo: false)],
        });

        var cut = Render(Listing(author: true), $"?dismissed={_ai1:D}", signedIn: true);

        cut.Find(".nm-undo [data-dismissed]").TextContent.ShouldBe("Removed from the list");
        cut.FindAll(".nm-undo img").ShouldBeEmpty();
        cut.FindAll(".nm-undo button[type=submit]").Select(b => b.TextContent).ShouldBe([UiText.UndoDismissal]);
        // The next best match is on top.
        cut.Find("[data-ai-matches] .nm-top h3 a").GetAttribute("href").ShouldBe($"/listings/{_ai2:D}");
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-4")]
    [InlineData("not-a-guid")]
    [InlineData("")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void ADismissedValueThatIsNoKnownId_ShowsNoUndoForAnotherListing(string value)
    {
        Matches(new ListingMatchesWire { AnalysisState = "Analysed", ChipItems = [], Items = [Card(_ai2, "Vector", 80)], DismissedItems = [Card(_ai1, "Vector", 98)] });

        var cut = Render(Listing(author: true), $"?dismissed={value}", signedIn: true);

        cut.FindAll(".nm-undo").ShouldBeEmpty();
    }

    // ---- the counter on create and edit

    [Fact]
    [Trait("AC", "FEAT-035/US-3")]
    public void Counter_IsInTheCreateForm_AndInTheEditForm_WithTheCurrentLength()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/listings/new");
        var create = Render<NewListing>(p => p.AddCascadingValue(_http));
        create.Find("#description").GetAttribute("data-char-count").ShouldBe("description-count");
        create.Find("#description-count").TextContent.ShouldBe("0 / 2000");
        create.Find("#description-count").HasAttribute("hidden").ShouldBeTrue();
        create.Find("#description-cut").GetAttribute("role").ShouldBe("status");
        create.Find("#description").GetAttribute("maxlength").ShouldBe("2000");

        _http.Request.ContentType = "multipart/form-data; boundary=test";
        _http.Request.Form = new FormCollection([]);
        _main.Setup(m => m.GetListingAsync(_id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Success(Listing(description: "Friendly cat", author: true)));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_id:D}/edit");
        var edit = Render<EditListing>(p => p.Add(c => c.Id, _id).AddCascadingValue(_http));
        edit.Find("#description").GetAttribute("data-char-count").ShouldBe("description-count");
        edit.Find("#description-count").TextContent.ShouldBe("12 / 2000");
        edit.Find("#description-cut").GetAttribute("role").ShouldBe("status");
        edit.Find("#description").GetAttribute("maxlength").ShouldBe("2000");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-3")]
    public void Counter_OnEdit_CountsALineBreakAsOneCharacter()
    {
        _http.Request.ContentType = "multipart/form-data; boundary=test";
        _http.Request.Form = new FormCollection([]);
        _main.Setup(m => m.GetListingAsync(_id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Success(Listing(description: "a\nb\nc", author: true)));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_id:D}/edit");

        var edit = Render<EditListing>(p => p.Add(c => c.Id, _id).AddCascadingValue(_http));

        edit.Find("#description-count").TextContent.ShouldBe("5 / 2000");
    }
}
