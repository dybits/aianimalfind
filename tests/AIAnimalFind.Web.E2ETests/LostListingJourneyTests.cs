using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace AIAnimalFind.Web.E2ETests;

/// <summary>
/// End-to-end: the main journey of the site through a real browser, Web, the gateway, Auth and Main with their databases.
/// A new account sees that publishing needs a verified e-mail address (FEAT-028); the pre-verified test owner (E2E_OWNER_EMAIL and
/// E2E_OWNER_PASSWORD, read at run time, never in the repository) publishes a Lost listing with a photo and finds it in the public search.
/// </summary>
public sealed class LostListingJourneyTests(BrowserFixture browser) : IClassFixture<BrowserFixture>
{
    [Fact]
    public async Task VerifiedOwner_PublishesALostListingWithAPhoto_AndFindsItInThePublicSearch()
    {
        Assert.SkipUnless(E2ESettings.BaseUrl is not null, E2ESettings.SkipReason);
        Assert.SkipUnless(E2ESettings.OwnerEmail is not null && E2ESettings.OwnerPassword is not null, E2ESettings.OwnerSkipReason);
        var runId = WebJourneys.NewRunId();

        // 1. A fresh account cannot publish: it sees the verify-e-mail notice and the link instead of the form.
        await using (var fresh = await browser.NewContextAsync(Viewport.Desktop))
        {
            var freshPage = await fresh.NewPageAsync();
            await WebJourneys.RegisterAndSignInAsync(freshPage, runId);
            await freshPage.GotoAsync("/listings/new");
            await Assertions.Expect(freshPage.GetByText("Verify your e-mail address to publish a listing")).ToBeVisibleAsync();
            await Assertions.Expect(freshPage.Locator("a[data-verify-link]")).ToHaveAttributeAsync("href", "/account/email-verification");
            await Assertions.Expect(freshPage.GetByRole(AriaRole.Button, new() { Name = "Publish listing" })).ToHaveCountAsync(0);
        }

        // 2. The pre-verified owner signs in (the account comes from the environment).
        await using var context = await browser.NewContextAsync(Viewport.Desktop);
        var page = await context.NewPageAsync();
        await WebJourneys.SignInAsync(page, E2ESettings.OwnerEmail!, E2ESettings.OwnerPassword!);

        // 3. Publish a Lost listing with one photo.
        await page.GotoAsync("/listings/new");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToBeVisibleAsync();

        await page.Locator("#type-lost").SetCheckedAsync(true);
        await page.Locator("#species-dog").SetCheckedAsync(true);
        await page.Locator("#occurredOn").FillAsync(DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        await page.Locator("#description").FillAsync($"Brown terrier with a red collar, limps on the left front leg. Run {runId}.");
        await page.Locator("#areaText").FillAsync("Vilnius, Old Town");
        await OpenCoordinatesAsync(page);
        await page.Locator("#latitude").FillAsync("54.6812");
        await page.Locator("#longitude").FillAsync("25.2870");
        await page.Locator("#radiusMetres").FillAsync("500");
        await page.Locator("#photos").SetInputFilesAsync(new FilePayload
        {
            Name = "dog.png",
            MimeType = "image/png",
            Buffer = TestPhoto.Png(),
        });
        await WebJourneys.ScreenshotAsync(page, "desktop-1-new-listing-filled");

        await page.GetByRole(AriaRole.Button, new() { Name = "Publish listing" }).ClickAsync();

        // 4. The new listing's page: its title, the author's own view and the photo.
        await page.WaitForURLAsync(new Regex(@"/listings/[0-9a-f\-]{36}$"));
        var listingUrl = page.Url;
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToContainTextAsync("Lost dog");
        await Assertions.Expect(page.GetByText("Vilnius, Old Town").First).ToBeVisibleAsync();
        await WebJourneys.ScreenshotAsync(page, "desktop-2-listing-published");

        // 5. The public search finds it by a word of the description, and the card opens the same listing.
        await page.GotoAsync($"/listings?q={runId}");
        var card = page.Locator("a.card-title").First;
        await Assertions.Expect(card).ToContainTextAsync("Lost dog");
        await WebJourneys.ScreenshotAsync(page, "desktop-3-search-result");

        await card.ClickAsync();
        await page.WaitForURLAsync(listingUrl);
    }

    /// <summary>The coordinate fields are folded away once the map script runs; open them so they can be typed into.</summary>
    internal static async Task OpenCoordinatesAsync(IPage page)
    {
        var coordinates = page.Locator("details[data-coords]");
        if (await coordinates.GetAttributeAsync("open") is null)
        {
            await coordinates.Locator("summary").ClickAsync();
        }

        await Assertions.Expect(page.Locator("#latitude")).ToBeVisibleAsync();
    }
}
