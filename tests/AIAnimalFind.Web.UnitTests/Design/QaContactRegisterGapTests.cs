using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Components.Contact;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using ContactPage = AIAnimalFind.Web.Components.Pages.Listings.ContactAuthor;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 5, QA round: the contact wording for Lost, Found and an unknown type in every state of the block and of the form.</summary>
public sealed class QaContactWordingGapTests : WebTestContext
{
    private static readonly Guid _listing = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _mine = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public QaContactWordingGapTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.Request.Method = "GET";
    }

    private static string Text(IRenderedComponent<ContactBlock> cut) => string.Concat(cut.Nodes.Select(n => n.TextContent));

    private static string Text(IRenderedComponent<ContactPage> cut) => string.Concat(cut.Nodes.Select(n => n.TextContent));

    private void EligibilityIs(string state) =>
        _main.Setup(m => m.GetContactEligibilityAsync(_listing, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactEligibilityWire>.Success(
            new ContactEligibilityWire
            {
                State = state,
                DailyLimit = 5,
                AvailableAgainAt = new DateTimeOffset(2026, 11, 5, 9, 0, 0, TimeSpan.Zero),
                OpenRequestSentAt = new DateTimeOffset(2026, 11, 3, 9, 0, 0, TimeSpan.Zero),
                EligibleListings = [new ContactCardWire { Id = _mine, Title = "Mine", Type = "Lost", Species = "Dog", AreaText = "Kaunas", OccurredOn = new DateOnly(2026, 10, 12), Available = true }],
            }));

    private IRenderedComponent<ContactBlock> RenderBlock(string? type, bool signedIn = true, bool? contactable = null, string status = "Active") =>
        Render<ContactBlock>(p => p
            .Add(b => b.ListingId, _listing).Add(b => b.ListingType, type).Add(b => b.Status, status).Add(b => b.SignedIn, signedIn).Add(b => b.Contactable, contactable)
            .AddCascadingValue(_http));

    public static TheoryData<string?, string, string, string> Roles => new()
    {
        { "Lost", "owner", "Contact the owner", "if the owner accepts." },
        { "Found", "finder", "Contact the finder", "if the finder accepts." },
        { null, "other person", "Send a contact request", "if the other person accepts." },
        { "Other", "other person", "Send a contact request", "if the other person accepts." },
        { "lost", "other person", "Send a contact request", "if the other person accepts." },
        { "", "other person", "Send a contact request", "if the other person accepts." },
    };

    [Theory]
    [Trait("AC", "FEAT-014/S5")]
    [MemberData(nameof(Roles))]
    public void Block_Available_ButtonAndHintFollowTheType(string? type, string role, string button, string hintEnd)
    {
        EligibilityIs("Available");

        var cut = RenderBlock(type);

        cut.Find("a[data-contact-button]").TextContent.ShouldBe(button);
        cut.Find("p.hint").TextContent.ShouldEndWith(hintEnd);
        Text(cut).ShouldNotContain("author", Case.Insensitive);
        role.ShouldNotBeNullOrEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-014/S5")]
    [MemberData(nameof(Roles))]
    public void Block_Visitor_LinkFollowsTheType(string? type, string role, string button, string hintEnd)
    {
        var cut = RenderBlock(type, signedIn: false);

        cut.Find("a[data-contact-signin]").TextContent.ShouldBe(button);
        cut.Find("p.hint").TextContent.ShouldBe("You will be asked to sign in first.");
        hintEnd.ShouldNotBeNull();
        role.ShouldNotBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-014/S5")]
    [InlineData("Lost", "To contact the owner, first publish your own listing.")]
    [InlineData("Found", "To contact the finder, first publish your own listing.")]
    [InlineData(null, "To send a request, first publish your own listing.")]
    [InlineData("Other", "To send a request, first publish your own listing.")]
    public void Block_NoEligibleListing_FollowsTheType(string? type, string expected)
    {
        EligibilityIs("NoEligibleListing");

        var cut = RenderBlock(type);

        cut.Find("[data-contact-state=NoEligibleListing]").TextContent.ShouldBe(expected);
    }

    [Theory]
    [Trait("AC", "FEAT-014/S5")]
    [InlineData("RequestOpen")]
    [InlineData("CoolDown")]
    [InlineData("AlreadyShared")]
    [InlineData("DailyLimit")]
    [InlineData("EmailNotVerified")]
    [InlineData("NotContactable")]
    [InlineData("OwnListing")]
    [InlineData("SomethingMainAddsLater")]
    public void Block_StatesThatDoNotNameThePerson_ReadTheSameForEveryType_AndNeverSayAuthor(string state)
    {
        EligibilityIs(state);

        var lost = Text(RenderBlock("Lost"));
        var found = Text(RenderBlock("Found"));
        var unknown = Text(RenderBlock(null));

        found.ShouldBe(lost);
        unknown.ShouldBe(lost);
        lost.ShouldNotContain("author", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S5")]
    public void Block_WhenMainCannotBeReached_SaysTheNeutralSentence_ForEveryType()
    {
        _main.Setup(m => m.GetContactEligibilityAsync(_listing, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));

        foreach (var type in new[] { "Lost", "Found", null })
        {
            var cut = RenderBlock(type);
            cut.Find("[data-contact-state=Unavailable]").TextContent.ShouldBe(ContactTexts.ContactUnavailable);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-014/S5")]
    public void Block_NotContactable_AndInactiveListing_KeepTheirSentence_ForEveryType()
    {
        foreach (var type in new[] { "Lost", "Found", null })
        {
            RenderBlock(type, contactable: false).Find("[data-contact-state=NotContactable]").TextContent.ShouldBe(ContactTexts.NoLongerAccepting);
            RenderBlock(type, status: "Closed").Find("[data-contact-state=NotContactable]").TextContent.ShouldBe(ContactTexts.NoLongerAccepting);
            RenderBlock(type, signedIn: false, status: "Closed").FindAll("[data-contact-section]").ShouldBeEmpty();
        }
    }

    // ---- the form, every eligibility state

    private IRenderedComponent<ContactPage> RenderForm()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listing:D}/contact");
        return Render<ContactPage>(p => p.Add(c => c.Id, _listing).AddCascadingValue(_http));
    }

    private void ListingReads(string? type) =>
        _main.Setup(m => m.GetListingAsync(_listing, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(
            new ListingDetailsWire { Id = _listing, Title = "A listing", Type = type }));

    [Theory]
    [Trait("AC", "FEAT-014/S5")]
    [InlineData("Lost", "Contact the owner")]
    [InlineData("Found", "Contact the finder")]
    [InlineData(null, "Contact request")]
    [InlineData("Other", "Contact request")]
    public void Form_EveryState_HasTheHeadingOfTheType_AndNoAuthorInTheText(string? type, string heading)
    {
        foreach (var state in new[] { "Available", "NoEligibleListing", "RequestOpen", "CoolDown", "AlreadyShared", "DailyLimit", "EmailNotVerified", "NotContactable", "OwnListing", "NewStateFromMain" })
        {
            EligibilityIs(state);
            ListingReads(type);

            var cut = RenderForm();

            cut.Find("h1").TextContent.ShouldBe(heading, $"state {state}");
            Text(cut).ShouldNotContain("author", Case.Insensitive, $"state {state}");
        }
    }

    [Theory]
    [Trait("AC", "FEAT-014/S5")]
    [InlineData(null, "other person")]
    [InlineData("Other", "other person")]
    public void Form_Available_WithAnUnknownType_UsesTheNeutralPersonEverywhere(string? type, string role)
    {
        EligibilityIs("Available");
        ListingReads(type);

        var cut = RenderForm();

        cut.Find("label[for=consent]").TextContent.ShouldBe($"I agree to share my e-mail address if the {role} accepts");
        cut.Find("legend").TextContent.ShouldBe($"Your listings to show the {role} (choose 1 to 3)");
        cut.Find("[data-target]").TextContent.ShouldContain("A listing");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S5")]
    public void Form_NoEligibleListing_WithAnUnknownType_IsNeutral()
    {
        EligibilityIs("NoEligibleListing");
        ListingReads("Other");

        RenderForm().Find("[data-no-eligible]").TextContent.ShouldBe("To send a request, first publish your own listing.");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S5")]
    public void Texts_NoStringOfTheContactTexts_ForAnyTypeContainsAuthor()
    {
        foreach (var type in new[] { "Lost", "Found", null, "Other", "" })
        {
            var texts = typeof(ContactTexts)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.ReturnType == typeof(string) && m.GetParameters() is [{ ParameterType: var t }] && t == typeof(string))
                .Select(m => (string)m.Invoke(null, [type])!);
            foreach (var text in texts)
            {
                text.ShouldNotContain("author", Case.Insensitive);
            }
        }

        typeof(ContactTexts).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(string) && f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!)
            .ShouldAllBe(text => !text.Contains("author", StringComparison.OrdinalIgnoreCase) || text.Length == 0);
    }
}

/// <summary>FEAT-014 slice 9, QA round: the four rows of the password table, with the value never echoed, and hostile or unusual inputs.</summary>
public sealed class QaRegisterConfirmGapTests : WebTestContext
{
    private readonly Mock<ISignInService> _signIn = new();
    private readonly DefaultHttpContext _http = new();

    public QaRegisterConfirmGapTests()
    {
        Services.AddSingleton(_signIn.Object);
        Services.AddSingleton<RedirectManager>();
        _signIn.Setup(s => s.RegisterAndSignInAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SignInOutcome.Failed(AuthFailure.OfSummary(AuthFailureKind.Unavailable, UiText.Unavailable)));
    }

    private static RegisterInput InputOf(IRenderedComponent<Register> cut) =>
        typeof(Register).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<RegisterInput>();

    private async Task<IRenderedComponent<Register>> SubmitAsync(string? email, string? password, string? confirm)
    {
        var cut = Render<Register>(p => p.AddCascadingValue(_http));
        var input = InputOf(cut);
        input.Email = email;
        input.Password = password;
        input.PasswordConfirm = confirm;
        await cut.Find("form").SubmitAsync();
        return cut;
    }

    private int AuthCalls => _signIn.Invocations.Count(i => i.Method.Name == nameof(ISignInService.RegisterAndSignInAsync));

    public static TheoryData<string?, string?, bool> FourRows => new()
    {
        { "Sunny-Meadow-42", "Sunny-Meadow-42", true },
        { "Sunny-Meadow-42", null, false },
        { "Sunny-Meadow-42", "", false },
        { "Sunny-Meadow-42", "Sunny-Meadow-43", false },
        { null, "Sunny-Meadow-42", false },
        { "", "Sunny-Meadow-42", false },
        { null, null, true },
    };

    [Theory]
    [Trait("AC", "FEAT-014/S9")]
    [MemberData(nameof(FourRows))]
    public async Task EveryRow_NoValueIsEchoed_BothModelFieldsAreNulled_AndAuthIsCalledOnlyWhenAllowed(string? password, string? confirm, bool callsAuth)
    {
        var cut = await SubmitAsync("anna.k@example.com", password, confirm);

        AuthCalls.ShouldBe(callsAuth ? 1 : 0);
        foreach (var box in cut.FindAll("input[type=password], input[data-password-input]"))
        {
            box.HasAttribute("value").ShouldBeFalse();
        }

        foreach (var secret in new[] { password, confirm }.Where(s => !string.IsNullOrEmpty(s)))
        {
            cut.Markup.ShouldNotContain(secret!);
        }

        var input = InputOf(cut);
        input.Password.ShouldBeNull();
        input.PasswordConfirm.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public async Task Unicode_PasswordsAreComparedExactly_AndNeverEchoed()
    {
        const string same = "Пароль-Пёс-2026-🐕";
        var match = await SubmitAsync("anna.k@example.com", same, same);
        AuthCalls.ShouldBe(1);
        match.Markup.ShouldNotContain(same);

        // The same letters in another normalisation form (precomposed Й against И plus a combining breve) are not the same password.
        var composed = "Йога-Йод-Мир-2026";
        var decomposed = composed.Normalize(System.Text.NormalizationForm.FormD);
        composed.ShouldNotBe(decomposed);
        var different = await SubmitAsync("anna.k@example.com", composed, decomposed);
        AuthCalls.ShouldBe(1);
        different.Find("#password-confirm-error").TextContent.ShouldContain("do not match");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public async Task VeryLongPasswords_AreHandled_WithoutEchoOrACrash()
    {
        var huge = new string('x', 200_000) + "1A";
        var cut = await SubmitAsync("anna.k@example.com", huge, huge + "y");

        AuthCalls.ShouldBe(0);
        cut.Find("#password-confirm-error").ShouldNotBeNull();
        cut.Markup.Length.ShouldBeLessThan(100_000);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public async Task WhitespaceOnlyConfirmation_AgainstARealPassword_IsAMismatch_NotAMissingField()
    {
        var cut = await SubmitAsync("anna.k@example.com", "Sunny-Meadow-42", "   ");

        AuthCalls.ShouldBe(0);
        cut.Find("#password-confirm-error").TextContent.ShouldContain("The passwords do not match. Please enter both again.");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public async Task EqualButTooWeakPasswords_TakeTodaysPath_TheServiceChecksThemAndTheSecondBoxStaysQuiet()
    {
        var cut = await SubmitAsync("anna.k@example.com", "short1", "short1");

        // Equal values are "today's path, unchanged": Web's own comparison has nothing to say, the sign-in service applies the usual rules.
        AuthCalls.ShouldBe(1);
        cut.FindAll("#password-confirm-error").ShouldBeEmpty();
        cut.Find("input#password-confirm").HasAttribute("aria-invalid").ShouldBeFalse();
        cut.Markup.ShouldNotContain("short1");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public async Task OnlyTheSecondBoxWrong_SummaryIsItsOwnSentence_AndFocusGoesToThePasswordBox()
    {
        var cut = await SubmitAsync("anna.k@example.com", "Sunny-Meadow-42", "Sunny-Meadow-4");

        cut.Find("#register-errors").TextContent.ShouldContain("The passwords do not match. Please enter both again.");
        cut.Find("#register-errors").TextContent.ShouldNotContain("Please correct the marked fields.");
        cut.FindAll("input[autofocus]").Select(i => i.Id).ShouldBe(["password"]);
        cut.Find("input#password-confirm").GetAttribute("aria-describedby")!.ShouldContain("password-confirm-error");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public async Task AWrongEmail_WithAMismatch_FocusesTheEmail_AndStillShowsBothErrors()
    {
        var cut = await SubmitAsync("not-an-email", "Sunny-Meadow-42", "Other-Meadow-42");

        AuthCalls.ShouldBe(0);
        cut.FindAll("input[autofocus]").Select(i => i.Id).ShouldBe(["email"]);
        cut.Find("#email-error").ShouldNotBeNull();
        cut.Find("#password-confirm-error").ShouldNotBeNull();
        cut.Markup.ShouldNotContain("Sunny-Meadow-42");
        cut.Markup.ShouldNotContain("Other-Meadow-42");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public async Task Resubmitting_AfterAMismatch_WithAMatch_CallsAuthOnce()
    {
        var cut = await SubmitAsync("anna.k@example.com", "Sunny-Meadow-42", "nope");
        AuthCalls.ShouldBe(0);

        var input = InputOf(cut);
        input.Email = "anna.k@example.com";
        input.Password = "Sunny-Meadow-42";
        input.PasswordConfirm = "Sunny-Meadow-42";
        await cut.Find("form").SubmitAsync();

        AuthCalls.ShouldBe(1);
        _signIn.Verify(s => s.RegisterAndSignInAsync(It.IsAny<HttpContext>(), "anna.k@example.com", "Sunny-Meadow-42", null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public void RegisterInput_HasNoToString_AndTheConfirmationNeverLeavesTheType()
    {
        typeof(RegisterInput).GetMethod(nameof(ToString), BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)!.DeclaringType.ShouldBe(typeof(object));
        typeof(RegisterInput).GetProperty(nameof(RegisterInput.PasswordConfirm))!.PropertyType.ShouldBe(typeof(string));

        // Not a record: a record's generated ToString and Equals would print or compare the passwords.
        typeof(RegisterInput).GetMethod("<Clone>$").ShouldBeNull();
    }
}
