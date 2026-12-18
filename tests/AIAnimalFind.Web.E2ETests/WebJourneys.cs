using Microsoft.Playwright;

namespace AIAnimalFind.Web.E2ETests;

/// <summary>The browser steps the tests share: create an account and sign in, take a screenshot.</summary>
internal static class WebJourneys
{
    /// <summary>
    /// Registers a new account through <c>/register</c>, which signs the person in. Every run uses a fresh
    /// address, so the tests never depend on an existing account. The password is a throw-away test value of this run.
    /// </summary>
    /// <summary>Signs in with an existing account (the pre-verified test owner) and waits until the session exists.</summary>
    public static async Task SignInAsync(IPage page, string email, string password)
    {
        await page.GotoAsync("/login");
        await page.Locator("#email").FillAsync(email);
        await page.Locator("#password").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        await Assertions.Expect(page.Locator("header form button:has-text('Sign out')")).ToBeAttachedAsync();
    }

    public static async Task<string> RegisterAndSignInAsync(IPage page, string runId)
    {
        var email = $"e2e-{runId}@example.test";
        var password = $"E2e-{runId}-Meadow";

        await page.GotoAsync("/register");
        await page.Locator("#email").FillAsync(email);
        await page.Locator("#password").FillAsync(password);
        await page.Locator("#password-confirm").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Create account" }).ClickAsync();

        // Registering signs the person in and opens the page that asks to verify the e-mail address. Only if that automatic
        // sign-in fails does the page show "please sign in" with the sign-in form, the address already filled in.
        var verifyPage = page.GetByRole(AriaRole.Heading, new() { Name = "Verify your e-mail", Level = 1 });
        var signInForm = page.GetByText("Your account was created. Please sign in.");
        await Assertions.Expect(verifyPage.Or(signInForm)).ToBeVisibleAsync();
        if (await signInForm.IsVisibleAsync())
        {
            await Assertions.Expect(page.Locator("#email")).ToHaveValueAsync(email);
            await page.Locator("#password").FillAsync(password);
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        }

        // Signed in: the account menu of the header holds "Sign out" (folded away until the menu opens). The banner asks to verify the address,
        // but it is hidden on the verification page where registration lands (FEAT-040), so look at it from the home page.
        await Assertions.Expect(page.Locator("header form button:has-text('Sign out')")).ToBeAttachedAsync();
        await Assertions.Expect(verifyPage.Or(page.GetByRole(AriaRole.Link, new() { Name = "Verify now" }))).ToBeVisibleAsync();
        if (await verifyPage.IsVisibleAsync())
        {
            await page.GotoAsync("/");
        }

        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Verify now" })).ToBeVisibleAsync();
        return email;
    }

    public static async Task ScreenshotAsync(IPage page, string name)
    {
        Directory.CreateDirectory(E2ESettings.ScreenshotFolder);
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(E2ESettings.ScreenshotFolder, $"{name}.png"),
            FullPage = true,
        });
    }

    /// <summary>A short id for this run: unique enough for test data, safe in an e-mail address and in a search term.</summary>
    public static string NewRunId() => Guid.NewGuid().ToString("N")[..10];
}
