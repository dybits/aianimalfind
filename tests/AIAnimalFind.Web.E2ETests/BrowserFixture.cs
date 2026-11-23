using Microsoft.Playwright;

namespace AIAnimalFind.Web.E2ETests;

/// <summary>
/// One Playwright driver and one Chromium for the whole test class. The browser starts only when the tests are enabled
/// (<see cref="E2ESettings.BaseUrl"/> is set), so a skipped run never looks for an installed browser.
/// </summary>
public sealed class BrowserFixture : IAsyncLifetime
{
    private IPlaywright? _playwright;

    public IBrowser? Browser { get; private set; }

    public async ValueTask InitializeAsync()
    {
        if (E2ESettings.BaseUrl is null)
        {
            return;
        }

        _playwright = await Playwright.CreateAsync();
        Browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = !E2ESettings.Headed,
            SlowMo = E2ESettings.Headed ? 250 : 0,
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (Browser is not null)
        {
            await Browser.DisposeAsync();
        }

        _playwright?.Dispose();
    }

    /// <summary>A fresh, isolated browser context (own cookies) with the given screen size; local HTTPS certificate accepted.</summary>
    public async Task<IBrowserContext> NewContextAsync(Viewport viewport)
    {
        var browser = Browser ?? throw new InvalidOperationException("The browser was not started: E2E_BASE_URL is not set.");
        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = E2ESettings.BaseUrl,
            IgnoreHTTPSErrors = true,
            ViewportSize = new ViewportSize { Width = viewport.Width, Height = viewport.Height },
            IsMobile = viewport.IsMobile,
            HasTouch = viewport.IsMobile,
            DeviceScaleFactor = viewport.IsMobile ? 2 : 1,
            Locale = "en-GB",
        });
        context.SetDefaultTimeout(15_000);
        return context;
    }
}

/// <summary>A screen size the tests run at.</summary>
public sealed record Viewport(string Name, int Width, int Height, bool IsMobile)
{
    public static readonly Viewport Desktop = new("desktop", 1280, 800, IsMobile: false);

    /// <summary>A common phone size (CSS pixels).</summary>
    public static readonly Viewport Phone = new("phone", 390, 844, IsMobile: true);
}
