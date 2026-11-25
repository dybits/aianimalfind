using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Main;

/// <summary>Where and how Web calls the Main API (<c>MainApi</c> section, ADR-0014). Contains no secret.</summary>
internal sealed class MainApiOptions
{
    public const string SectionName = "MainApi";
    public const string BaseUrlKey = SectionName + ":BaseUrl";
    public const string TimeoutKey = SectionName + ":Timeout";
    public const string UploadTimeoutKey = SectionName + ":UploadTimeout";

    /// <summary>Absolute https base address of Main, path <c>/</c>, no credentials, query or fragment.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>
    /// Per-call timeout of ordinary calls. Above the 60 s connect timeout of Main's serverless database it would have to be to survive a
    /// resume, but a page that hangs for a minute is no answer either: a call that takes longer is shown as "temporarily unavailable".
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Per-call timeout of the multipart upload (five photos of five megabytes over a mobile connection). 120 s so a publish can wait for a cold start (ADR-0031).</summary>
    public TimeSpan UploadTimeout { get; set; } = TimeSpan.FromSeconds(120);
}

/// <summary>Validates <see cref="MainApiOptions"/>. Messages name only the configuration key, never its value.</summary>
internal sealed class MainApiOptionsValidator : IValidateOptions<MainApiOptions>
{
    internal static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(2);
    internal static readonly TimeSpan MinUploadTimeout = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan MaxUploadTimeout = TimeSpan.FromMinutes(5);

    public ValidateOptionsResult Validate(string? name, MainApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            failures.Add($"{MainApiOptions.BaseUrlKey} is required.");
        }
        else if (!IsValidBaseUrl(options.BaseUrl))
        {
            failures.Add($"{MainApiOptions.BaseUrlKey} must be an absolute https URL with the path '/' and without credentials, query or fragment.");
        }

        if (options.Timeout < MinTimeout || options.Timeout > MaxTimeout)
        {
            failures.Add($"{MainApiOptions.TimeoutKey} must be between 2 seconds and 2 minutes.");
        }

        if (options.UploadTimeout < MinUploadTimeout || options.UploadTimeout > MaxUploadTimeout)
        {
            failures.Add($"{MainApiOptions.UploadTimeoutKey} must be between 10 seconds and 5 minutes.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsValidBaseUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(uri.UserInfo)
        && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment)
        && uri.AbsolutePath == "/";
}
