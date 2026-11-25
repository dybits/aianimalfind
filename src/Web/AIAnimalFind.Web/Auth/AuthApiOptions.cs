using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Auth;

/// <summary>Where and how Web calls the Auth API (<c>AuthApi</c> section). Contains no secret.</summary>
internal sealed class AuthApiOptions
{
    public const string SectionName = "AuthApi";
    public const string BaseUrlKey = SectionName + ":BaseUrl";
    public const string TimeoutKey = SectionName + ":Timeout";
    public const string LogoutTimeoutKey = SectionName + ":LogoutTimeout";

    /// <summary>Absolute https base address of Auth, path <c>/</c>, no credentials, query or fragment.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>
    /// Per-call timeout of refresh, "me", confirm-email and resend. Register, login and Google sign-in do <b>not</b> use it: they wait within
    /// <c>ColdStart:MaxWait</c> (120 s) for a cold start (ADR-0031). Above Auth's 60 s SQL connect timeout so that a serverless database resume does not turn a refresh
    /// into an indeterminate result.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(65);

    /// <summary>Timeout of the best-effort logout call.</summary>
    public TimeSpan LogoutTimeout { get; set; } = TimeSpan.FromSeconds(10);
}

/// <summary>Validates <see cref="AuthApiOptions"/>. Messages name only the configuration key, never its value.</summary>
internal sealed class AuthApiOptionsValidator : IValidateOptions<AuthApiOptions>
{
    internal static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(2);
    internal static readonly TimeSpan MinLogoutTimeout = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan MaxLogoutTimeout = TimeSpan.FromSeconds(30);

    public ValidateOptionsResult Validate(string? name, AuthApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            failures.Add($"{AuthApiOptions.BaseUrlKey} is required.");
        }
        else if (!IsValidBaseUrl(options.BaseUrl))
        {
            failures.Add($"{AuthApiOptions.BaseUrlKey} must be an absolute https URL with the path '/' and without credentials, query or fragment.");
        }

        if (options.Timeout < MinTimeout || options.Timeout > MaxTimeout)
        {
            failures.Add($"{AuthApiOptions.TimeoutKey} must be between 5 seconds and 2 minutes.");
        }

        if (options.LogoutTimeout < MinLogoutTimeout || options.LogoutTimeout > MaxLogoutTimeout)
        {
            failures.Add($"{AuthApiOptions.LogoutTimeoutKey} must be between 1 and 30 seconds.");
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
