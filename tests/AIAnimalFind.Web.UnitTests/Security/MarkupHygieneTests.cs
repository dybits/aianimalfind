using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using AdminIndex = AIAnimalFind.Web.Components.Pages.Admin.Index;

namespace AIAnimalFind.Web.UnitTests.Security;

/// <summary>
/// Every page and shared component in its main states renders markup that the strict content security policy accepts: no script
/// element, no inline style, no event handler attribute, no script URL (US-8/S4). Hooks for scripts are <c>data-</c> attributes.
/// </summary>
public sealed class MarkupHygieneTests : WebTestContext
{
    private readonly Mock<ISignInService> _signIn = new();
    private readonly DefaultHttpContext _http = new();

    public MarkupHygieneTests()
    {
        Services.AddSingleton(_signIn.Object);
        Services.AddSingleton<RedirectManager>();
    }

    private static void AssertClean(IRenderedComponent<IComponent> cut, string state)
    {
        // The only script element a component may emit is a module loaded from this site's js folder (the Google button).
        foreach (var script in cut.FindAll("script"))
        {
            script.GetAttribute("type").ShouldBe("module", $"{state}: script type");
            script.GetAttribute("src").ShouldNotBeNull($"{state}: script src").ShouldStartWith("/js/", customMessage: $"{state}: script source");
            script.TextContent.ShouldBeEmpty($"{state}: inline script body");
        }

        cut.FindAll("link, style, iframe, object, embed, base").ShouldBeEmpty($"{state}: embedded resource element");

        foreach (var element in cut.FindAll("*"))
        {
            foreach (var attribute in element.Attributes)
            {
                attribute.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase).ShouldBeFalse($"{state}: <{element.LocalName} {attribute.Name}>");
                attribute.Name.ShouldNotBe("style", $"{state}: <{element.LocalName}> style attribute");
                if (attribute.Name is "href" or "src" or "action" or "formaction")
                {
                    attribute.Value.TrimStart().StartsWith("javascript:", StringComparison.OrdinalIgnoreCase).ShouldBeFalse($"{state}: script URL");
                }
            }
        }

        cut.FindAll("h1").Count.ShouldBeLessThanOrEqualTo(1, $"{state}: one h1");
    }

    private static DefaultHttpContext Http(int status = 200) => new() { Response = { StatusCode = status } };

    private void SetupOutcome(SignInOutcome outcome)
    {
        _signIn.Setup(s => s.SignInWithPasswordAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(outcome);
        _signIn.Setup(s => s.RegisterAndSignInAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(outcome);
    }

    private IRenderedComponent<TPage> RenderAt<TPage>(string uri)
        where TPage : IComponent
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<TPage>(p => p.AddCascadingValue(_http));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public void StaticPages_AreClean()
    {
        AssertClean(Render<Home>(p => p.AddCascadingValue(State(Anonymous()))), "home anonymous");
        AssertClean(Render<Home>(p => p.AddCascadingValue(State(User()))), "home signed in");
        AssertClean(Render<Account>(p => p.AddCascadingValue(State(User("<b>x</b>@e.com")))), "account");
        AssertClean(Render<AdminIndex>(), "admin");
        AssertClean(Render<AccessDenied>(), "access denied");
        AssertClean(Render<Error>(p => p.AddCascadingValue(Http(500))), "error");
        AssertClean(Render<NotFound>(p => p.AddCascadingValue(Http(404))), "not found");
        AssertClean(Render<NotFound>(p => p.AddCascadingValue(Http(400))), "not found as error");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public void Layout_AndHeader_AreClean()
    {
        AssertClean(Render<SiteHeader>(p => p.AddCascadingValue(State(Anonymous()))), "header anonymous");
        AssertClean(Render<SiteHeader>(p => p.AddCascadingValue(State(User("<script>alert(1)</script>@e.com", "User", "Admin")))), "header admin with markup email");
        AssertClean(Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(b => b.AddMarkupContent(0, "<h1>Body</h1>"))).AddCascadingValue(State(User()))), "layout");
        AssertClean(Render<SkipLink>(), "skip link");
        AssertClean(Render<ErrorSummary>(p => p.Add(x => x.Messages, ["<script>alert(1)</script>"])), "error summary");
        AssertClean(Render<PasswordInput>(p => p.Add(x => x.Error, "x")), "password input");
        AssertClean(Render<SubmitButton>(p => p.Add(x => x.Label, "Go").Add(x => x.RetryAfter, TimeSpan.FromSeconds(30))), "submit button throttled");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public async Task LoginPage_InItsStates_IsClean()
    {
        AssertClean(RenderAt<Login>("/login"), "login");
        AssertClean(RenderAt<Login>("/login?reason=session-ended&returnUrl=%2Faccount"), "login session ended");
        AssertClean(RenderAt<Login>("/login?reason=%3Cscript%3E&returnUrl=javascript%3Aalert(1)"), "login hostile query");

        foreach (var failure in new[]
        {
            AuthFailure.OfFields(new Dictionary<string, string> { ["email"] = UiText.EmailRequired, ["password"] = UiText.PasswordRequired }),
            AuthFailure.OfSummary(AuthFailureKind.InvalidCredentials, UiText.InvalidCredentials),
            AuthFailure.OfSummary(AuthFailureKind.Throttled, UiText.Throttled("45 seconds"), TimeSpan.FromSeconds(45)),
        })
        {
            SetupOutcome(new SignInOutcome.Failed(failure));
            var cut = RenderAt<Login>("/login");
            await cut.Find("form").SubmitAsync();
            AssertClean(cut, $"login {failure.Kind}");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public async Task RegisterPage_InItsStates_IsClean()
    {
        AssertClean(RenderAt<Register>("/register"), "register");

        foreach (var outcome in new SignInOutcome[]
        {
            new SignInOutcome.Failed(AuthFailure.OfSummary(AuthFailureKind.Conflict, UiText.AccountExists)),
            new SignInOutcome.Failed(AuthFailure.OfFields(new Dictionary<string, string> { ["password"] = UiText.PasswordTooShort })),
            new SignInOutcome.Failed(AuthFailure.OfSummary(AuthFailureKind.Throttled, UiText.SignUpThrottled("30 minutes"), TimeSpan.FromMinutes(30))),
            new SignInOutcome.AccountCreatedPleaseSignIn("<script>x</script>@example.com"),
        })
        {
            SetupOutcome(outcome);
            var cut = RenderAt<Register>("/register");
            await cut.Find("form").SubmitAsync();
            AssertClean(cut, $"register {outcome.GetType().Name}");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    [Trait("AC", "FEAT-004/US-3/S1")]
    public async Task GoogleArea_OnLoginAndRegister_IsCleanInItsStates()
    {
        SetGoogle(enabled: true, clientId: "x\"><script>alert(1)</script>");

        AssertClean(RenderAt<Login>("/login"), "login with Google");
        AssertClean(RenderAt<Login>("/login?returnUrl=javascript%3Aalert(1)"), "login with Google, hostile return url");
        AssertClean(RenderAt<Register>("/register"), "register with Google");

        SetupOutcome(new SignInOutcome.Failed(AuthFailure.OfSummary(AuthFailureKind.Conflict, UiText.AccountExists)));
        var duplicate = RenderAt<Register>("/register");
        await duplicate.Find("form").SubmitAsync();
        AssertClean(duplicate, "register duplicate with Google");
        duplicate.FindAll(".conflict-links a").Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S1")]
    public async Task PasswordFields_NeverCarryAValue_InAnyRenderedState()
    {
        SetupOutcome(new SignInOutcome.Failed(AuthFailure.OfSummary(AuthFailureKind.InvalidCredentials, UiText.InvalidCredentials)));
        var login = RenderAt<Login>("/login");
        var input = typeof(LoginForm).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(login.FindComponent<LoginForm>().Instance).ShouldBeOfType<LoginInput>();
        input.Password = "Typed-Password-9";
        await login.Find("form").SubmitAsync();

        login.Markup.ShouldNotContain("Typed-Password-9");
        login.FindAll("input[type=password]").ShouldAllBe(i => !i.HasAttribute("value"));
        login.FindAll("input[type=text]").ShouldBeEmpty();

        // FEAT-014: the registration page after a refused confirmation shows neither typed password.
        var register = RenderAt<Register>("/register");
        var registerInput = typeof(Register).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(register.Instance).ShouldBeOfType<AIAnimalFind.Web.Components.Account.RegisterInput>();
        registerInput.Email = "anna.k@example.com";
        registerInput.Password = "Typed-Password-9";
        registerInput.PasswordConfirm = "Typed-Other-Pass-8";
        await register.Find("form").SubmitAsync();

        register.Markup.ShouldNotContain("Typed-Password-9");
        register.Markup.ShouldNotContain("Typed-Other-Pass-8");
        register.FindAll("input[type=password]").Count.ShouldBe(2);
        register.FindAll("input[type=password]").ShouldAllBe(i => !i.HasAttribute("value"));
        register.FindAll("#password-confirm-error").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public async Task ListingPages_InTheirStatesWithHostileText_AreClean()
    {
        var main = new Mock<AIAnimalFind.Web.Main.IMainApiClient>();
        MainClientDefaults.NoMatches(main);
        var id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
        var photo = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
        const string hostile = "<script>alert(1)</script><img src=x onerror=alert(1)>";
        Services.AddSingleton(main.Object);
        Services.AddSingleton<AIAnimalFind.Web.Main.MainResultNavigation>();
        Services.AddSingleton(new AIAnimalFind.Web.Main.ListingInputValidator(TimeProvider.System));
        Services.AddSingleton(TimeProvider.System);
        _http.RequestServices = new ServiceCollection().BuildServiceProvider();
        _http.Request.ContentType = "multipart/form-data; boundary=x";
        _http.Request.Form = new FormCollection([]);

        main.Setup(m => m.GetListingAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(AIAnimalFind.Web.Main.MainResult<AIAnimalFind.Web.Main.ListingDetailsWire>.Success(
            new AIAnimalFind.Web.Main.ListingDetailsWire
            {
                Id = id,
                Title = hostile,
                Type = "Found",
                Species = "Cat",
                Status = "Active",
                AreaText = hostile,
                Description = hostile,
                Breed = hostile,
                Colour = hostile,
                Photos = [new AIAnimalFind.Web.Main.PhotoWire(photo, 0)],
                Viewer = new AIAnimalFind.Web.Main.ViewerWire(true, false),
                ChipNumber = hostile,
                ApproximateLocation = new AIAnimalFind.Web.Main.ApproximateLocationWire(1, 2, 500),
            }));
        AssertClean(Render<AIAnimalFind.Web.Components.Pages.Listings.ListingDetails>(p => p.Add(c => c.Id, id).AddCascadingValue(_http)), "listing details");

        main.Setup(m => m.GetMyListingsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(AIAnimalFind.Web.Main.MainResult<AIAnimalFind.Web.Main.MyListingsWire>.Success(
            new AIAnimalFind.Web.Main.MyListingsWire
            {
                Total = 2,
                Page = 1,
                PageSize = 20,
                Items =
                [
                    new AIAnimalFind.Web.Main.MyListingWire { Id = id, Title = hostile, Status = "Active", AreaText = hostile, ThumbnailPhotoId = photo, NewMatchCount = 2 },
                    new AIAnimalFind.Web.Main.MyListingWire { Id = id, Title = hostile, Status = "Removed", AreaText = hostile, RemovalReason = hostile, ThumbnailPhotoId = photo },
                ],
            }));
        AssertClean(RenderAt<AIAnimalFind.Web.Components.Pages.My.MyListings>("/my/listings"), "my listings");

        // Publishing needs a verified address (FEAT-028): the unverified notice is checked first, then the form itself with a verified session.
        AssertClean(RenderAt<AIAnimalFind.Web.Components.Pages.Listings.NewListing>("/listings/new?type=found"), "new listing, unverified");
        _http.User = VerifiedUser();
        var form = RenderAt<AIAnimalFind.Web.Components.Pages.Listings.NewListing>("/listings/new?type=found");
        AssertClean(form, "new listing");
        await form.Find("form").SubmitAsync();
        AssertClean(form, "new listing with errors");
    }

    [Fact]
    [Trait("AC", "FEAT-036/US-1")]
    public void MyListings_TitleThatBreaksOutOfAnAttribute_StaysInsideTheAriaLabels()
    {
        var main = new Mock<AIAnimalFind.Web.Main.IMainApiClient>();
        var id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
        const string hostile = "\"><script>alert(1)</script><a onfocus=\"alert(1)\" x=\"";
        Services.AddSingleton(main.Object);
        Services.AddSingleton<AIAnimalFind.Web.Main.MainResultNavigation>();
        main.Setup(m => m.GetMyListingsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(AIAnimalFind.Web.Main.MainResult<AIAnimalFind.Web.Main.MyListingsWire>.Success(
            new AIAnimalFind.Web.Main.MyListingsWire
            {
                Total = 2,
                Page = 1,
                PageSize = 20,
                Items =
                [
                    new AIAnimalFind.Web.Main.MyListingWire { Id = id, Title = hostile, Status = "Active", AreaText = hostile, NewMatchCount = 2 },
                    new AIAnimalFind.Web.Main.MyListingWire { Id = id, Title = hostile, Status = "Closed", AreaText = hostile },
                ],
            }));

        var cut = RenderAt<AIAnimalFind.Web.Components.Pages.My.MyListings>("/my/listings");

        AssertClean(cut, "my listings, attribute breakout");
        cut.FindAll("script").ShouldBeEmpty();
        var labelled = cut.FindAll("[aria-label]").Where(e => e.GetAttribute("aria-label")!.Contains("alert(1)", StringComparison.Ordinal)).ToList();
        labelled.Count.ShouldBeGreaterThanOrEqualTo(4);
        labelled.ShouldAllBe(e => e.GetAttribute("aria-label")!.Contains(hostile, StringComparison.Ordinal));
        cut.FindAll("[onfocus]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public async Task ManagePages_WithHostileText_AreClean()
    {
        var main = new Mock<AIAnimalFind.Web.Main.IMainApiClient>();
        MainClientDefaults.NoMatches(main);
        var id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
        var photo = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
        const string hostile = "<script>alert(1)</script><img src=x onerror=alert(1)>";
        Services.AddSingleton(main.Object);
        Services.AddSingleton<AIAnimalFind.Web.Main.MainResultNavigation>();
        Services.AddSingleton(new AIAnimalFind.Web.Main.ListingInputValidator(TimeProvider.System));
        Services.AddSingleton(TimeProvider.System);
        _http.RequestServices = new ServiceCollection().BuildServiceProvider();
        _http.Request.ContentType = "multipart/form-data; boundary=x";
        _http.Request.Form = new FormCollection([]);

        var listing = new AIAnimalFind.Web.Main.ListingDetailsWire
        {
            Id = id,
            Title = hostile,
            Type = "Found",
            Species = "Cat",
            Status = "Active",
            AreaText = hostile,
            Description = hostile,
            Breed = hostile,
            Colour = hostile,
            Photos = [new AIAnimalFind.Web.Main.PhotoWire(photo, 0)],
            Viewer = new AIAnimalFind.Web.Main.ViewerWire(true, false),
            ChipNumber = "A1",
            ExactLocation = new AIAnimalFind.Web.Main.ExactLocationWire(54.1, 25.1, 500),
            Version = "AAAAAAAAB9E=",
        };
        main.Setup(m => m.GetListingAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(AIAnimalFind.Web.Main.MainResult<AIAnimalFind.Web.Main.ListingDetailsWire>.Success(listing));

        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{id:D}/edit");
        var edit = Render<AIAnimalFind.Web.Components.Pages.Listings.EditListing>(p => p.Add(c => c.Id, id).AddCascadingValue(_http));
        AssertClean(edit, "edit listing");
        await edit.Find("form").SubmitAsync();
        AssertClean(edit, "edit listing with errors");
        AssertClean(Render<AIAnimalFind.Web.Components.Pages.Listings.CloseListing>(p => p.Add(c => c.Id, id).AddCascadingValue(_http)), "close listing");
        AssertClean(Render<AIAnimalFind.Web.Components.Pages.Listings.DeleteListing>(p => p.Add(c => c.Id, id).AddCascadingValue(_http)), "delete listing");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void ListingMarkup_HasNoMailtoOrTelLink_AndOnlyTheStaffPagesShowAnAccountEmailAsText()
    {
        var listingMarkup = SourceTree.ShippedFiles()
            .Where(file => file.EndsWith(".razor", StringComparison.Ordinal))
            .Where(file => file.Contains(Path.Combine("Components", "Listings"), StringComparison.Ordinal)
                           || file.Contains(Path.Combine("Components", "Pages", "Listings"), StringComparison.Ordinal)
                           || file.Contains(Path.Combine("Components", "Pages", "Admin"), StringComparison.Ordinal))
            .ToDictionary(file => Path.GetRelativePath(SourceTree.WebProject, file), File.ReadAllText);

        listingMarkup.ShouldNotBeEmpty();
        foreach (var (file, text) in listingMarkup)
        {
            text.ShouldNotContain("mailto:", Case.Insensitive, file);
            text.ShouldNotContain("tel:", Case.Insensitive, file);
            text.ShouldNotContain("type=\"tel\"", Case.Insensitive, file);
            text.ShouldNotContain("ShowEmail", Case.Sensitive, file);
            text.ShouldNotContain("ShowPhone", Case.Sensitive, file);
        }

        listingMarkup.Where(pair => pair.Value.Contains("AuthorEmail", StringComparison.Ordinal)).Select(pair => Path.GetFileName(pair.Key))
            .ShouldBe(["ListingDetails.razor", "StaffListing.razor"], ignoreOrder: true);
        File.Exists(Path.Combine(SourceTree.WebProject, "Components", "Listings", "ContactBlock.razor")).ShouldBeFalse();
        File.Exists(Path.Combine(SourceTree.WebProject, "Components", "Listings", "ContactFields.razor")).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Security")]
    public void PickerComponents_InTheirStates_AreClean()
    {
        var hostile = "\"><script>alert(1)</script>";
        AIAnimalFind.Web.Places.PlaceSuggestion[] items = [new(hostile, hostile, 54.1, 25.1)];
        var errors = new AIAnimalFind.Web.Main.ListingFormErrors(
            new Dictionary<string, string[]> { ["latitude"] = [hostile], ["placeQuery"] = [hostile] },
            []);

        foreach (var (map, search) in new[] { (true, true), (true, false), (false, true), (false, false) })
        {
            using var context = new PickerContext(map, search);
            AssertClean(context.Render<AIAnimalFind.Web.Components.Listings.LocationPicker>(p => p
                .Add(x => x.Input, new AIAnimalFind.Web.Main.ListingFormInput { PlaceQuery = hostile, Latitude = hostile })
                .Add(x => x.Errors, errors)
                .Add(x => x.Suggestions, items)
                .Add(x => x.PlaceMessage, hostile)), $"picker map={map} search={search}");
        }

        AssertClean(Render<AIAnimalFind.Web.Components.Listings.PlaceSuggestions>(p => p.Add(x => x.Items, items)), "suggestions radios");
        AssertClean(Render<AIAnimalFind.Web.Components.Listings.PlaceSuggestions>(p => p.Add(x => x.Items, items).Add(x => x.AsLinks, true).Add(x => x.LinkFor, _ => "/listings?lat=54.100")), "suggestions links");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void PickerPagesAndComponents_NameNoThirdPartyHost_ExceptTheCopyrightLink()
    {
        var files = new[]
        {
            Path.Combine("Components", "Listings", "LocationPicker.razor"),
            Path.Combine("Components", "Listings", "PlaceSuggestions.razor"),
            Path.Combine("Components", "Listings", "ListingFormFields.razor"),
            Path.Combine("Components", "Pages", "Listings", "NewListing.razor"),
            Path.Combine("Components", "Pages", "Listings", "EditListing.razor"),
            Path.Combine("Components", "Pages", "Listings", "SearchListings.razor"),
            Path.Combine("Components", "App.razor"),
        };

        var hosts = files
            .SelectMany(file => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(SourceTree.WebProject, file)), @"https?://[^\s""'<>]+").Select(m => m.Value))
            .ToList();

        hosts.Distinct().ShouldBe(["https://www.openstreetmap.org/copyright"]);
        hosts.Count.ShouldBe(2);
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "App.razor")).ShouldNotContain("cdn", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void TheAppShell_LoadsLeafletOnTheMapPagesOnly_AndBeforeTheModules()
    {
        var app = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "App.razor")).ReplaceLineEndings("\n");

        var leaflet = app.IndexOf("lib/leaflet/leaflet.js", StringComparison.Ordinal);
        var css = app.IndexOf("lib/leaflet/leaflet.css", StringComparison.Ordinal);
        var firstModule = app.IndexOf("type=\"module\"", StringComparison.Ordinal);
        leaflet.ShouldBeGreaterThan(0);
        leaflet.ShouldBeLessThan(firstModule);
        css.ShouldBeGreaterThan(0);
        app.LastIndexOf("@if (LoadMap)", leaflet, StringComparison.Ordinal).ShouldBeGreaterThan(app.IndexOf("<Routes />", StringComparison.Ordinal));
        app.LastIndexOf("@if (LoadMap)", css, StringComparison.Ordinal).ShouldBeGreaterThan(0);
        app.ShouldContain("ListingPaths.UsesMap(HttpContext.Request.Path)");
    }

    /// <summary>A bUnit context with the map and the address search switched as asked, for the picker states.</summary>
    private sealed class PickerContext : WebTestContext
    {
        public PickerContext(bool map, bool search)
        {
            SetMap(map);
            SetGeocoding(search);
        }
    }
}
