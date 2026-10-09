namespace Auth.Infrastructure.Google;

/// <summary>
/// Google sign-in settings, bound from <c>Authentication:Google</c> (ADR-0009). None of them is a secret: the client ID is
/// public (it is visible on every page that shows the Google button) and the ID-token flow needs no client secret, so
/// nothing about Google lives in Key Vault.
/// </summary>
public sealed class GoogleOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Authentication:Google";

    /// <summary>The configuration key of the switch.</summary>
    public const string EnabledKey = SectionName + ":Enabled";

    /// <summary>The configuration key of the OAuth client ID (the audience of every accepted ID token).</summary>
    public const string ClientIdKey = SectionName + ":ClientId";

    /// <summary>The configuration key of the maximum age of an ID token.</summary>
    public const string MaxTokenAgeKey = SectionName + ":MaxTokenAge";

    /// <summary>The configuration key of the clock skew.</summary>
    public const string ClockSkewKey = SectionName + ":ClockSkew";

    /// <summary>The shortest accepted <see cref="MaxTokenAge"/>.</summary>
    public static readonly TimeSpan MinimumMaxTokenAge = TimeSpan.FromMinutes(1);

    /// <summary>The longest accepted <see cref="MaxTokenAge"/>.</summary>
    public static readonly TimeSpan MaximumMaxTokenAge = TimeSpan.FromMinutes(10);

    /// <summary>The largest accepted <see cref="ClockSkew"/>.</summary>
    public static readonly TimeSpan MaximumClockSkew = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Whether Google sign-in exists at all. When <see langword="false"/> (the default) the endpoint and the Development
    /// test page are not mapped (404) and no other Google value is needed; password login is unaffected.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// The OAuth 2.0 client ID of the Google Cloud project (<c>&lt;digits&gt;-&lt;id&gt;.apps.googleusercontent.com</c>).
    /// Public. Required when <see cref="Enabled"/>.
    /// </summary>
    public string? ClientId { get; set; }

    /// <summary>
    /// How old a Google ID token may be, measured from its <c>iat</c> claim (1 to 10 minutes, default 5). Together with the
    /// single-use ledger this bounds the replay window of a stolen token.
    /// </summary>
    public TimeSpan MaxTokenAge { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Tolerance for clock differences between Google and this service (0 to 5 minutes, default 1).</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(1);
}
