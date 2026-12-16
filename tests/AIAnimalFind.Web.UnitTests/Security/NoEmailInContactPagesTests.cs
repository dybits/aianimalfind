using System.Text.Json;
using System.Text.RegularExpressions;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using ContactPage = AIAnimalFind.Web.Components.Pages.Listings.ContactAuthor;
using DetailsPage = AIAnimalFind.Web.Components.Pages.My.ContactRequestDetails;
using ListingDetailsPage = AIAnimalFind.Web.Components.Pages.Listings.ListingDetails;
using ListPage = AIAnimalFind.Web.Components.Pages.My.ContactRequests;

namespace AIAnimalFind.Web.UnitTests.Security;

/// <summary>
/// Cross-cutting checks of the contact pages (T36). Privacy (BR-1, BR-9): no e-mail address, no mailto link and no address field is rendered
/// anywhere on them, even when Main sent one by mistake - the wire models do not read it. Accessibility (WCAG 2.2 AA smoke): one h1, a label
/// for every field, named navigation, alternative text, a focus target for errors, 44 px targets in the stylesheet.
/// </summary>
public sealed partial class NoEmailInContactPagesTests : WebTestContext
{
    private static readonly Guid _id = Guid.Parse("11111111-aaaa-4aaa-8aaa-111111111111");
    private static readonly Guid _target = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _mine = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
    private static readonly Guid _photo = Guid.Parse("11111111-1111-4111-8111-111111111111");

    // Main sends "email", "requesterEmail", "phone" ... by mistake: none of it may reach a page.
    private const string Leak = "\"email\":\"leak.person@example.com\",\"requesterEmail\":\"requester.leak@example.com\",\"phone\":\"+370 600 00000\",\"authorEmail\":\"author.leak@example.com\"";

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<Microsoft.AspNetCore.Authentication.IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public NoEmailInContactPagesTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.User = User("anna.k@example.com");
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Form = new FormCollection([]);
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(\.[A-Za-z0-9\-]+)+")]
    private static partial Regex Address();

    private static string CardJson(Guid id, string title) =>
        $$"""{"id":"{{id}}","title":"{{title}}","type":"Lost","species":"Dog","areaText":"Kaunas","occurredOn":"2026-10-12","sightingOnly":false,"thumbnailPhotoId":"{{_photo}}","available":true,{{Leak}}}""";

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, _json)!;

    private IRenderedComponent<ContactPage> Form()
    {
        _main.Setup(m => m.GetContactEligibilityAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactEligibilityWire>.Success(
            Read<ContactEligibilityWire>($$"""{"state":"Available",{{Leak}},"eligibleListings":[{{CardJson(_mine, "My lost dog Rex")}},{{CardJson(Guid.NewGuid(), "My found cat")}}]}""")));
        _main.Setup(m => m.GetListingAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(new ListingDetailsWire { Id = _target, Title = "Found cat" }));
        _http.Request.Method = "GET";
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_target:D}/contact");
        return Render<ContactPage>(p => p.Add(c => c.Id, _target).AddCascadingValue(_http));
    }

    private IRenderedComponent<DetailsPage> Details(string status, bool author, string? delivery = null, string query = "")
    {
        var attached = author ? $",\"attached\":[{CardJson(_mine, "My lost dog Rex")}]" : string.Empty;
        _main.Setup(m => m.GetContactRequestAsync(_id, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactRequestDetailWire>.Success(Read<ContactRequestDetailWire>(
            $$"""{"id":"{{_id}}","status":"{{status}}","createdAt":"2026-10-28T09:00:00+00:00","expiresAt":"2026-11-04T09:00:00+00:00",{{Leak}},"target":{{CardJson(_target, "Found cat")}}{{attached}},"emailDelivery":{{(delivery is null ? "null" : "\"" + delivery + "\"")}}}""")));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/my/contact-requests/{_id:D}{query}");
        return Render<DetailsPage>(p => p.Add(c => c.Id, _id).AddCascadingValue(_http));
    }

    private IRenderedComponent<ListPage> List(string box)
    {
        _main.Setup(m => m.GetContactRequestsAsync(box, 1, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactRequestPageWire>.Success(Read<ContactRequestPageWire>(
            $$"""{"items":[{"id":"{{_id}}","box":"{{box}}","status":"Accepted",{{Leak}},"createdAt":"2026-10-28T09:00:00+00:00","target":{{CardJson(_target, "Found cat")}},"attachedCount":1,"emailDelivery":"Sent"}],"page":1,"pageSize":20,"total":1}""")));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/my/contact-requests?box={box}");
        return Render<ListPage>(p => p.AddCascadingValue(_http));
    }

    private IRenderedComponent<ListingDetailsPage> ListingBlock(string state)
    {
        _main.Setup(m => m.GetListingAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(new ListingDetailsWire
        {
            Id = _target,
            Title = "Found cat",
            Type = "Found",
            Species = "Cat",
            Status = "Active",
            AreaText = "Vilnius",
            OccurredOn = new DateOnly(2026, 10, 14),
            Viewer = new ViewerWire(false, false),
        }));
        _main.Setup(m => m.GetContactEligibilityAsync(_target, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactEligibilityWire>.Success(Read<ContactEligibilityWire>($$"""{"state":"{{state}}",{{Leak}}}""")));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_target:D}");
        return Render<ListingDetailsPage>(p => p.Add(c => c.Id, _target).AddCascadingValue(_http).AddCascadingValue(State(User("anna.k@example.com"))));
    }

    public static TheoryData<string> PageNames() => new() { "form", "list-received", "list-sent", "open-author", "open-requester", "accepted-author", "accepted-requester", "not-accepted", "confirm-accept", "confirm-withdraw", "listing-available", "listing-open", "listing-cooldown" };

    private IRenderedComponent<IComponent> RenderNamed(string name) => name switch
    {
        "form" => Form(),
        "list-received" => List("received"),
        "list-sent" => List("sent"),
        "open-author" => Details("Open", author: true),
        "open-requester" => Details("Open", author: false),
        "accepted-author" => Details("Accepted", author: true, delivery: "Pending"),
        "accepted-requester" => Details("Accepted", author: false, delivery: "Sent"),
        "not-accepted" => Details("NotAccepted", author: false),
        "confirm-accept" => Details("Open", author: true, query: "?confirm=accept"),
        "confirm-withdraw" => Details("Open", author: false, query: "?confirm=withdraw"),
        "listing-available" => ListingBlock("Available"),
        "listing-open" => ListingBlock("RequestOpen"),
        "listing-cooldown" => ListingBlock("CoolDown"),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    // ---- privacy ----

    [Theory]
    [Trait("AC", "FEAT-011/NFR-Privacy")]
    [MemberData(nameof(PageNames))]
    public void NoContactPage_RendersAnAddress_AMailtoLink_OrAnAddressField(string name)
    {
        var cut = RenderNamed(name);

        Address().IsMatch(cut.Markup).ShouldBeFalse($"{name}: an e-mail address is rendered");
        cut.Markup.ShouldNotContain("mailto:", Case.Insensitive);
        cut.Markup.ShouldNotContain("tel:", Case.Insensitive);
        cut.Markup.ShouldNotContain("leak", Case.Insensitive);
        cut.Markup.ShouldNotContain("+370");
        cut.FindAll("input[type=email], input[type=tel], input[name*=mail i], input[name*=phone i], textarea").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Privacy")]
    public void TheContactWireModels_ReadNoAddressOrPhone_OnlyTheDeliveryState()
    {
        var wires = typeof(ContactCardWire).Assembly.GetTypes()
            .Where(t => t.Namespace == typeof(ContactCardWire).Namespace && t.Name.StartsWith("Contact", StringComparison.Ordinal) && t.Name.EndsWith("Wire", StringComparison.Ordinal))
            .ToList();

        wires.Count.ShouldBeGreaterThanOrEqualTo(7);
        foreach (var type in wires)
        {
            type.GetProperties().Select(p => p.Name)
                .Where(n => n.Contains("Email", StringComparison.OrdinalIgnoreCase) || n.Contains("Phone", StringComparison.OrdinalIgnoreCase) || n.Contains("Mail", StringComparison.OrdinalIgnoreCase))
                .ShouldAllBe(n => n == "EmailDelivery", type.Name);
        }

        // The create request carries the consent and ids only.
        typeof(CreateContactRequestWire).GetProperties().Select(p => p.Name).Order().ShouldBe(["AttachedListingIds", "Consent", "ConsentVersion", "ListingId"]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Privacy")]
    public void TheContactSources_NameNoAddressField_AndRenderNoMailto()
    {
        string[] files =
        [
            Path.Combine("Components", "Pages", "Listings", "ContactAuthor.razor"),
            Path.Combine("Components", "Pages", "My", "ContactRequests.razor"),
            Path.Combine("Components", "Pages", "My", "ContactRequestDetails.razor"),
            Path.Combine("Components", "Contact", "ContactBlock.razor"),
            Path.Combine("Components", "Contact", "ContactCard.razor"),
            Path.Combine("Components", "Contact", "RequestPoster.razor"),
        ];

        foreach (var file in files)
        {
            var source = File.ReadAllText(Path.Combine(SourceTree.WebProject, file));
            source.ShouldNotContain("mailto:", Case.Insensitive, file);
            source.ShouldNotContain("type=\"email\"", Case.Insensitive, file);
            source.ShouldNotContain("AuthorEmail", Case.Sensitive, file);
            source.ShouldNotContain("RequesterEmail", Case.Sensitive, file);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Privacy")]
    public void SignedInPersonsOwnAddress_IsNotRenderedByTheContactPagesThemselves()
    {
        // The header (not part of these pages) shows the account address to its owner; the pages do not repeat it.
        Details("Accepted", author: true, delivery: "Sent").Markup.ShouldNotContain("anna.k@example.com");
        Form().Markup.ShouldNotContain("anna.k@example.com");
    }

    // ---- accessibility smoke ----

    [Theory]
    [Trait("AC", "FEAT-011/NFR-Accessibility")]
    [MemberData(nameof(PageNames))]
    public void EveryContactPage_HasOneH1_NamedNavigation_AltOnImages_AndLabelledFields(string name)
    {
        var cut = RenderNamed(name);

        if (!name.StartsWith("listing-", StringComparison.Ordinal))
        {
            cut.FindAll("h1").Count.ShouldBe(1, $"{name}: h1");
        }

        foreach (var nav in cut.FindAll("nav"))
        {
            nav.GetAttribute("aria-label").ShouldNotBeNullOrWhiteSpace($"{name}: nav needs a name");
        }

        foreach (var image in cut.FindAll("img"))
        {
            image.HasAttribute("alt").ShouldBeTrue($"{name}: img alt");
        }

        foreach (var input in cut.FindAll("input:not([type=hidden])"))
        {
            var id = input.GetAttribute("id");
            id.ShouldNotBeNullOrEmpty($"{name}: input needs an id");
            cut.FindAll($"label[for='{id}']").Count.ShouldBe(1, $"{name}: label for {id}");
        }

        foreach (var link in cut.FindAll("a"))
        {
            link.TextContent.Trim().ShouldNotBeEmpty($"{name}: link text ({link.GetAttribute("href")})");
        }

        foreach (var button in cut.FindAll("button"))
        {
            button.TextContent.Trim().ShouldNotBeEmpty($"{name}: button text");
        }

        foreach (var section in cut.FindAll("section"))
        {
            (section.HasAttribute("aria-label") || section.HasAttribute("aria-labelledby")).ShouldBeTrue($"{name}: a section needs a name");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Accessibility")]
    public void TheForm_GroupsTheChoices_InAFieldsetWithALegend_AndDescribesTheConsent()
    {
        var cut = Form();

        cut.Find("fieldset legend").TextContent.ShouldNotBeNullOrWhiteSpace();
        cut.Find("fieldset").GetAttribute("aria-describedby")!.ShouldContain("attach-hint");
        cut.Find("#consent").GetAttribute("aria-describedby")!.ShouldContain("consent-hint");
        cut.Find("#attach-max").GetAttribute("role").ShouldBe("status");
        cut.Find("#attach-max").HasAttribute("hidden").ShouldBeTrue();
        cut.Find("button[type=submit]").TextContent.Trim().ShouldNotBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Accessibility")]
    public async Task ARefusedForm_PutsItsErrorSummaryInAFocusTarget()
    {
        var cut = Form();
        _http.Request.Method = "POST";
        var again = Render<ContactPage>(p => p.Add(c => c.Id, _target).AddCascadingValue(_http));

        await again.Find("form[method=post]").SubmitAsync();

        var target = again.Find("[data-focus-on-load]");
        target.GetAttribute("tabindex").ShouldBe("-1");
        target.QuerySelector("[role=alert]").ShouldNotBeNull();
        cut.FindAll("[data-focus-on-load]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Accessibility")]
    public void TheScript_FocusesTheErrorSummary_AndLimitsTheChoice_WithoutInlineCode()
    {
        var script = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "js", "forms.js"));

        script.ShouldContain("[data-focus-on-load]");
        script.ShouldContain("[data-max-select]");
        script.ShouldNotContain("innerHTML");
        script.ShouldNotContain("eval(");
        script.ShouldNotContain("localStorage");
        script.ShouldNotContain("document.cookie");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Accessibility")]
    public void TheStylesheet_GivesTheContactControlsA44PixelTarget_AndAOneColumnLayoutAtPhoneWidth()
    {
        var css = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css"));

        Regex.IsMatch(css, @"\.contact-tabs a\s*\{[^}]*min-height:\s*44px", RegexOptions.Singleline).ShouldBeTrue("tabs");
        Regex.IsMatch(css, @"\.contact-card-choice label\s*\{[^}]*min-height:\s*44px", RegexOptions.Singleline).ShouldBeTrue("choice cards");
        Regex.IsMatch(css, @"\.button\s*\{[^}]*min-height:\s*44px", RegexOptions.Singleline).ShouldBeTrue("buttons");
        css.ShouldContain("@media (max-width: 30em)");
    }
}
