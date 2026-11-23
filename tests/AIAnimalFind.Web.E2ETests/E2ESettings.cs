namespace AIAnimalFind.Web.E2ETests;

/// <summary>The environment variables that switch the browser tests on and steer them.</summary>
public static class E2ESettings
{
    /// <summary>The reason shown for every skipped browser test.</summary>
    public const string SkipReason =
        "Browser test: set E2E_BASE_URL to a running Web app (for example https://localhost:7201) to run it. See tests/AIAnimalFind.Web.E2ETests/README.md.";

    /// <summary><c>E2E_BASE_URL</c>: the address of the running Web app. Not set: every browser test is skipped.</summary>
    public static string? BaseUrl => Environment.GetEnvironmentVariable("E2E_BASE_URL") is { Length: > 0 } url ? url.TrimEnd('/') : null;

    /// <summary><c>E2E_HEADED=1</c>: show the browser window and slow the steps down, to watch a run.</summary>
    public static bool Headed => Environment.GetEnvironmentVariable("E2E_HEADED") is "1" or "true";

    /// <summary>
    /// <c>E2E_SCREENSHOTS</c>: a folder for a screenshot of every important step. Default: <c>screenshots</c> under the test output folder.
    /// </summary>
    public static string ScreenshotFolder =>
        Environment.GetEnvironmentVariable("E2E_SCREENSHOTS") is { Length: > 0 } folder
            ? folder
            : Path.Combine(AppContext.BaseDirectory, "screenshots");
}
