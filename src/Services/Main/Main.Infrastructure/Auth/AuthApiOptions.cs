using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Auth;

/// <summary>Where Main finds the Auth service (<c>AuthApi</c> section): the signing keys now, the current roles of staff later. Contains no secret.</summary>
public sealed class AuthApiOptions
{
    public const string SectionName = "AuthApi";
    public const string BaseUrlKey = SectionName + ":BaseUrl";

    /// <summary>Absolute https base address of Auth, path <c>/</c>, no credentials, query or fragment.</summary>
    public string? BaseUrl { get; set; }
}

/// <summary>Validates <see cref="AuthApiOptions"/>. Messages name only the configuration key, never its value.</summary>
public sealed class AuthApiOptionsValidator : IValidateOptions<AuthApiOptions>
{
    public ValidateOptionsResult Validate(string? name, AuthApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            return ValidateOptionsResult.Fail($"{AuthApiOptions.BaseUrlKey} is required.");
        }

        return IsValidBaseUrl(options.BaseUrl)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"{AuthApiOptions.BaseUrlKey} must be an absolute https URL with the path '/' and without credentials, query or fragment.");
    }

    private static bool IsValidBaseUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(uri.UserInfo)
        && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment)
        && uri.AbsolutePath == "/";
}
