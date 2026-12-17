using Microsoft.Playwright;

namespace AIAnimalFind.Web.E2ETests;

/// <summary>
/// End-to-end on a phone-sized screen: the publish form refused by the server shows an error summary, an error next to each wrong
/// field and the focus on the first one, and no page of the journey is wider than the screen.
/// </summary>
public sealed class PhoneFormValidationTests(BrowserFixture browser) : IClassFixture<BrowserFixture>
{
    [Fact]
    public async Task PublishForm_OnAPhone_ShowsTheFieldErrors_AndNoPageScrollsSideways()
    {
        Assert.SkipUnless(E2ESettings.BaseUrl is not null, E2ESettings.SkipReason);
        Assert.SkipUnless(E2ESettings.OwnerEmail is not null && E2ESettings.OwnerPassword is not null, E2ESettings.OwnerSkipReason);

        await using var context = await browser.NewContextAsync(Viewport.Phone);
        var page = await context.NewPageAsync();

        // The home page and the menu on a phone: the links sit behind the "Menu" button.
        await page.GotoAsync("/");
        await AssertFitsTheScreenAsync(page);
        var menu = page.Locator("details.menu > summary");
        await Assertions.Expect(menu).ToBeVisibleAsync();
        await menu.ClickAsync();
        await Assertions.Expect(page.Locator("details.menu")).ToHaveAttributeAsync("open", string.Empty);
        await WebJourneys.ScreenshotAsync(page, "phone-1-home-menu-open");

        // The publish form needs a verified e-mail address (FEAT-028): the pre-verified test owner signs in.
        await WebJourneys.SignInAsync(page, E2ESettings.OwnerEmail!, E2ESettings.OwnerPassword!);
        await AssertFitsTheScreenAsync(page);

        // Send the publish form with only the type chosen.
        await page.GotoAsync("/listings/new");
        await AssertFitsTheScreenAsync(page);
        await page.Locator("#type-lost").SetCheckedAsync(true);
        await page.Locator("#latitude").Or(page.Locator("details[data-coords] summary")).First.WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Publish listing" }).ClickAsync();

        // The server answers with the same page: a summary, a message next to each wrong field, the focus on the first one.
        var summary = page.Locator(".error-summary[role=alert]");
        await Assertions.Expect(summary).ToBeVisibleAsync();
        await Assertions.Expect(summary).ToContainTextAsync("Please correct the marked fields.");
        await Assertions.Expect(page.Locator("#species")).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(page.Locator("#species-error")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#type-lost")).ToBeCheckedAsync();
        // The keyboard starts at the first wrong field (species), so a person on a phone can correct it at once.
        await Assertions.Expect(page.Locator("#species-dog")).ToBeFocusedAsync();

        await AssertFitsTheScreenAsync(page);
        await WebJourneys.ScreenshotAsync(page, "phone-2-publish-form-errors");
    }

    /// <summary>A responsive page never needs sideways scrolling: the document is not wider than the viewport.</summary>
    private static async Task AssertFitsTheScreenAsync(IPage page)
    {
        var widths = await page.EvaluateAsync<int[]>(
            "() => [document.documentElement.scrollWidth, document.documentElement.clientWidth]");
        widths[0].ShouldBeLessThanOrEqualTo(widths[1], $"{page.Url} is wider than the phone screen");
    }
}
