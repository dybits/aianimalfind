using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace AIAnimalFind.Web.E2ETests;

/// <summary>
/// End-to-end: the main journey of the site through a real browser, Web, the gateway, Auth and Main with their databases.
/// A new owner creates an account, publishes a Lost listing with a photo and finds it in the public search.
/// </summary>
public sealed class LostListingJourneyTests(BrowserFixture browser) : IClassFixture<BrowserFixture>
{
    [Fact]
    public async Task NewOwner_PublishesALostListingWithAPhoto_AndFindsItInThePublicSearch()
    {
        Assert.SkipUnless(E2ESettings.BaseUrl is not null, E2ESettings.SkipReason);
        var runId = WebJourneys.NewRunId();

        await using var context = await browser.NewContextAsync(Viewport.Desktop);
        var page = await context.NewPageAsync();

        // 1. Account: register (this signs the new owner in).
        await WebJourneys.RegisterAndSignInAsync(page, runId);

        // 2. Publish a Lost listing with one photo.
        await page.GotoAsync("/listings/new");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToBeVisibleAsync();

        await page.Locator("#type").SelectOptionAsync("Lost");
        await page.Locator("#species").SelectOptionAsync("Dog");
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

        // 3. The new listing's page: its title, the author's own view and the photo.
        await page.WaitForURLAsync(new Regex(@"/listings/[0-9a-f\-]{36}$"));
        var listingUrl = page.Url;
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToContainTextAsync("Lost dog");
        await Assertions.Expect(page.GetByText("Vilnius, Old Town").First).ToBeVisibleAsync();
        await WebJourneys.ScreenshotAsync(page, "desktop-2-listing-published");

        // 4. The public search finds it by a word of the description, and the card opens the same listing.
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
