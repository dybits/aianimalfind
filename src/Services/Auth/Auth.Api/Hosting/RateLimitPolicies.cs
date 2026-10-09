using System.Threading.RateLimiting;

namespace Auth.Api.Hosting;

/// <summary>
/// The named rate-limit policies. Every policy is a sliding window partitioned by client IP only (never by email or
/// body), so unknown emails are throttled exactly like known ones. Nothing is queued.
/// </summary>
internal static class RateLimitPolicies
{
    /// <summary>Policy of <c>POST /api/auth/register</c>.</summary>
    public const string Register = "register";

    /// <summary>Policy of <c>POST /api/auth/login</c>.</summary>
    public const string Login = "login";

    /// <summary>Policy of <c>POST /api/auth/refresh</c> and <c>POST /api/auth/logout</c>.</summary>
    public const string Refresh = "refresh";

    /// <summary>Policy of <c>POST /api/auth/google</c>.</summary>
    public const string Google = "google";

    public static RateLimitPartition<string> CreateRegister(HttpContext context, RateLimitingOptions options) =>
        Create(context, options.Register);

    public static RateLimitPartition<string> CreateLogin(HttpContext context, RateLimitingOptions options) =>
        Create(context, options.Login);

    public static RateLimitPartition<string> CreateRefresh(HttpContext context, RateLimitingOptions options) =>
        Create(context, options.Refresh);

    public static RateLimitPartition<string> CreateGoogle(HttpContext context, RateLimitingOptions options) =>
        Create(context, options.Google);

    internal static RateLimitRule RuleFor(string? policyName, RateLimitingOptions options) => policyName switch
    {
        Register => options.Register,
        Login => options.Login,
        Refresh => options.Refresh,
        Google => options.Google,
        _ => options.Refresh,
    };

    private static RateLimitPartition<string> Create(HttpContext context, RateLimitRule rule) =>
        RateLimitPartition.GetSlidingWindowLimiter(
            HttpContextClientIpAccessor.GetClientIp(context),
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = rule.PermitLimit,
                Window = rule.Window,
                SegmentsPerWindow = rule.Segments,
                QueueLimit = 0,
                AutoReplenishment = true,
            });
}
