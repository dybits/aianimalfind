using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Places;

/// <summary>
/// Address search through the public Nominatim service (<c>Geocoding</c> section, ADR-0019). Public configuration only: the contact
/// is published to the OpenStreetMap Foundation in the User-Agent on purpose, it is not a secret. Off unless a setting switches it on
/// (the kill switch the Nominatim usage policy asks for).
/// </summary>
internal sealed class GeocodingOptions
{
    public const string SectionName = "Geocoding";
    public const string EnabledKey = SectionName + ":Enabled";
    public const string BaseUrlKey = SectionName + ":BaseUrl";
    public const string ContactKey = SectionName + ":Contact";
    public const string TimeoutKey = SectionName + ":Timeout";
    public const string MinIntervalKey = SectionName + ":MinInterval";
    public const string PerCallerLimitKey = SectionName + ":PerCallerLimit";
    public const string PerCallerWindowKey = SectionName + ":PerCallerWindow";
    public const string CacheDurationKey = SectionName + ":CacheDuration";
    public const string EmptyCacheDurationKey = SectionName + ":EmptyCacheDuration";
    public const string CacheMaxEntriesKey = SectionName + ":CacheMaxEntries";
    public const string BackOffKey = SectionName + ":BackOff";

    /// <summary>Switches address search on. When off, <c>/places/search</c> answers 404 and the forms show coordinates only.</summary>
    public bool Enabled { get; set; }

    /// <summary>Absolute https address of the Nominatim server, path <c>/</c>, no credentials, query or fragment.</summary>
    public string? BaseUrl { get; set; } = "https://nominatim.openstreetmap.org/";

    /// <summary>A public contact for the User-Agent: an <c>https:</c> address or a <c>mailto:</c> address. Required when enabled. Not a secret.</summary>
    public string? Contact { get; set; }

    /// <summary>The total budget of one search (waiting for the gate included). 1 to 5 seconds.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>The least time between two requests to Nominatim for the whole application. Policy floor: 1 second.</summary>
    public TimeSpan MinInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>How many searches one person (account, else address) may make per <see cref="PerCallerWindow"/>.</summary>
    public int PerCallerLimit { get; set; } = 20;

    /// <summary>The window of <see cref="PerCallerLimit"/>.</summary>
    public TimeSpan PerCallerWindow { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How long a result list is kept.</summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromHours(24);

    /// <summary>How long an empty result is kept.</summary>
    public TimeSpan EmptyCacheDuration { get; set; } = TimeSpan.FromHours(1);

    /// <summary>The most cached queries.</summary>
    public int CacheMaxEntries { get; set; } = 2000;

    /// <summary>How long no request is sent after Nominatim refused one (403 or 429).</summary>
    public TimeSpan BackOff { get; set; } = TimeSpan.FromMinutes(5);
}

/// <summary>Validates <see cref="GeocodingOptions"/>. Messages name only the configuration key, never its value.</summary>
internal sealed class GeocodingOptionsValidator : IValidateOptions<GeocodingOptions>
{
    internal const int MaxContactLength = 200;

    public ValidateOptionsResult Validate(string? name, GeocodingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (!IsValidBaseUrl(options.BaseUrl))
        {
            failures.Add($"{GeocodingOptions.BaseUrlKey} must be an absolute https URL with the path '/' and without credentials, query or fragment.");
        }

        Between(failures, options.Timeout, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), GeocodingOptions.TimeoutKey, "1 and 5 seconds");

        if (options.MinInterval < TimeSpan.FromSeconds(1) || options.MinInterval > TimeSpan.FromMinutes(1))
        {
            failures.Add($"{GeocodingOptions.MinIntervalKey} must be between 1 second (the Nominatim policy) and 1 minute.");
        }

        if (options.PerCallerLimit is < 1 or > 1000)
        {
            failures.Add($"{GeocodingOptions.PerCallerLimitKey} must be between 1 and 1000.");
        }

        Between(failures, options.PerCallerWindow, TimeSpan.FromSeconds(1), TimeSpan.FromHours(1), GeocodingOptions.PerCallerWindowKey, "1 second and 1 hour");
        Between(failures, options.CacheDuration, TimeSpan.FromSeconds(1), TimeSpan.FromDays(7), GeocodingOptions.CacheDurationKey, "1 second and 7 days");
        Between(failures, options.EmptyCacheDuration, TimeSpan.FromSeconds(1), TimeSpan.FromDays(7), GeocodingOptions.EmptyCacheDurationKey, "1 second and 7 days");
        Between(failures, options.BackOff, TimeSpan.FromSeconds(1), TimeSpan.FromHours(1), GeocodingOptions.BackOffKey, "1 second and 1 hour");

        if (options.CacheMaxEntries is < 1 or > 100_000)
        {
            failures.Add($"{GeocodingOptions.CacheMaxEntriesKey} must be between 1 and 100000.");
        }

        if (options.Enabled)
        {
            if (string.IsNullOrWhiteSpace(options.Contact))
            {
                failures.Add($"{GeocodingOptions.ContactKey} is required when {GeocodingOptions.EnabledKey} is true.");
            }
            else if (!IsValidContact(options.Contact))
            {
                failures.Add($"{GeocodingOptions.ContactKey} must be an https: or mailto: address of printable ASCII characters, at most {MaxContactLength} long.");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    /// <summary>An <c>https:</c> or <c>mailto:</c> address in printable ASCII (no spaces, no control characters, no parentheses: they end the comment of the User-Agent).</summary>
    internal static bool IsValidContact(string value)
    {
        if (value.Length > MaxContactLength)
        {
            return false;
        }

        if (!value.StartsWith("https:", StringComparison.OrdinalIgnoreCase) && !value.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return value.All(c => c is > ' ' and < '\u007f' and not '(' and not ')');
    }

    internal static bool IsValidBaseUrl(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(uri.UserInfo)
        && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment)
        && uri.AbsolutePath == "/";

    private static void Between(List<string> failures, TimeSpan value, TimeSpan min, TimeSpan max, string key, string range)
    {
        if (value < min || value > max)
        {
            failures.Add($"{key} must be between {range}.");
        }
    }
}
