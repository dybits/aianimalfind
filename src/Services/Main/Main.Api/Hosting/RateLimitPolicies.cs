using System.Threading.RateLimiting;

namespace Main.Api.Hosting;

/// <summary>
/// The named rate-limit policies. Every policy is a sliding window and nothing is queued. Reads follow the client IP (Web forwards the
/// browser address); owner writes follow the authenticated caller (<c>sub</c>), so a user cannot be throttled by, or hide behind,
/// another address.
/// </summary>
internal static class RateLimitPolicies
{
    /// <summary>Owner writes: per authenticated caller.</summary>
    public const string Write = "write";

    /// <summary>Create attempts with photos: per authenticated caller, a lower limit than <see cref="Write"/>.</summary>
    public const string Upload = "upload";

    /// <summary>Contact details: per authenticated caller.</summary>
    public const string Contact = "contact";

    /// <summary>Listing detail reads: per client IP.</summary>
    public const string Read = "read";

    /// <summary>Listing search: per client IP.</summary>
    public const string Search = "search";

    /// <summary>Photo reads: per client IP.</summary>
    public const string Photos = "photos";

    /// <summary>Moderation endpoints: per authenticated caller.</summary>
    public const string Moderation = "moderation";

    /// <summary>Prefix of a partition key made from the access token subject.</summary>
    internal const string SubjectKeyPrefix = "sub:";

    /// <summary>Prefix of a partition key made from the client IP.</summary>
    internal const string IpKeyPrefix = "ip:";

    private const int MaxSubjectLength = 64;

    public static RateLimitPartition<string> CreateWrite(HttpContext context, RateLimitingOptions options) =>
        BySubject(context, options, options.Write);

    public static RateLimitPartition<string> CreateContact(HttpContext context, RateLimitingOptions options) =>
        BySubject(context, options, options.Contact);

    public static RateLimitPartition<string> CreateModeration(HttpContext context, RateLimitingOptions options) =>
        BySubject(context, options, options.Moderation);

    public static RateLimitPartition<string> CreateUpload(HttpContext context, RateLimitingOptions options) =>
        BySubject(context, options, options.Upload);

    private static RateLimitPartition<string> BySubject(HttpContext context, RateLimitingOptions options, RateLimitRule rule)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);

        var user = context.User;
        var subject = user.Identity?.IsAuthenticated == true ? user.FindFirst("sub")?.Value : null;
        var key = subject is { Length: > 0 and <= MaxSubjectLength }
            ? SubjectKeyPrefix + subject
            : IpKeyPrefix + HttpContextClientIp.Get(context);

        return Window(key, rule);
    }

    /// <summary>
    /// The second, chained limit of the contact endpoint: per client IP. Every other endpoint gets no limit from this partition.
    /// </summary>
    public static RateLimitPartition<string> CreateContactPerIp(HttpContext context, RateLimitingOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);

        var policy = context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()?.PolicyName;
        return policy == Contact
            ? ByIp(context, options.ContactPerIp)
            : RateLimitPartition.GetNoLimiter("none");
    }

    public static RateLimitPartition<string> CreateRead(HttpContext context, RateLimitingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return ByIp(context, options.Read);
    }

    public static RateLimitPartition<string> CreateSearch(HttpContext context, RateLimitingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return ByIp(context, options.Search);
    }

    public static RateLimitPartition<string> CreatePhotos(HttpContext context, RateLimitingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return ByIp(context, options.Photos);
    }

    internal static RateLimitRule RuleFor(string? policyName, RateLimitingOptions options) => policyName switch
    {
        Write => options.Write,
        Upload => options.Upload,
        Contact => options.Contact,
        Read => options.Read,
        Search => options.Search,
        Photos => options.Photos,
        Moderation => options.Moderation,
        _ => options.Write,
    };

    private static RateLimitPartition<string> ByIp(HttpContext context, RateLimitRule rule)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Window(IpKeyPrefix + HttpContextClientIp.Get(context), rule);
    }

    private static RateLimitPartition<string> Window(string key, RateLimitRule rule) =>
        RateLimitPartition.GetSlidingWindowLimiter(
            key,
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = rule.PermitLimit,
                Window = rule.Window,
                SegmentsPerWindow = rule.Segments,
                QueueLimit = 0,
                AutoReplenishment = true,
            });
}
