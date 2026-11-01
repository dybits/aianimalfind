using System.Threading.RateLimiting;

namespace Auth.Api.Hosting;

/// <summary>
/// The named rate-limit policies. Every policy is a sliding window; the anonymous endpoints are partitioned by client IP only
/// (never by email or body), so unknown emails are throttled exactly like known ones. Only the role management policy follows
/// the authenticated caller. Nothing is queued.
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

    /// <summary>Policy of the role management endpoints (<c>/api/auth/users</c>): per authenticated caller, else per client IP.</summary>
    public const string RoleManagement = "role-management";

    /// <summary>Policy of the account deletion endpoints (<c>/api/auth/me/deletion</c>, both verbs): per authenticated caller, else per client IP.</summary>
    public const string AccountDeletion = "account-deletion";

    /// <summary>Policy of <c>GET /api/auth/me/deletion</c>: its own, more generous budget, so reading the page never uses up the budget of the delete call.</summary>
    public const string AccountDeletionInfo = "account-deletion-info";

    /// <summary>Policy of <c>POST /api/auth/email-verification/confirm</c> (anonymous): per client IP.</summary>
    public const string EmailVerificationConfirm = "email-verification-confirm";

    /// <summary>Policy of <c>POST /api/auth/me/email-verification</c> (resend): per authenticated caller, else per client IP.</summary>
    public const string EmailVerificationResend = "email-verification-resend";

    /// <summary>Prefix of a partition key made from the access token subject.</summary>
    internal const string SubjectKeyPrefix = "sub:";

    /// <summary>Prefix of a partition key made from the client IP when there is no authenticated caller.</summary>
    internal const string IpKeyPrefix = "ip:";

    private const int MaxSubjectLength = 64;

    public static RateLimitPartition<string> CreateRegister(HttpContext context, RateLimitingOptions options) =>
        Create(context, options.Register);

    public static RateLimitPartition<string> CreateLogin(HttpContext context, RateLimitingOptions options) =>
        Create(context, options.Login);

    public static RateLimitPartition<string> CreateRefresh(HttpContext context, RateLimitingOptions options) =>
        Create(context, options.Refresh);

    public static RateLimitPartition<string> CreateGoogle(HttpContext context, RateLimitingOptions options) =>
        Create(context, options.Google);

    /// <summary>
    /// The role management partition: the <c>sub</c> claim of an authenticated caller (so one Admin cannot be throttled by, or hide
    /// behind, another address), otherwise the client IP. Needs the authentication middleware to run before the rate limiter.
    /// </summary>
    public static RateLimitPartition<string> CreateRoleManagement(HttpContext context, RateLimitingOptions options) =>
        Window(CallerKey(context), options.RoleManagement);

    /// <summary>
    /// The account deletion partition (both verbs share it): the <c>sub</c> of the authenticated caller, otherwise the client IP. Needs the
    /// authentication middleware to run before the rate limiter.
    /// </summary>
    public static RateLimitPartition<string> CreateAccountDeletion(HttpContext context, RateLimitingOptions options) =>
        Window(CallerKey(context), options.AccountDeletion);

    /// <summary>The partition of the deletion info call: the same caller key, but its own rule (and so its own counter).</summary>
    public static RateLimitPartition<string> CreateAccountDeletionInfo(HttpContext context, RateLimitingOptions options) =>
        Window(CallerKey(context), options.AccountDeletionInfo);

    /// <summary>The confirm partition: the client IP only (the endpoint is anonymous, the token is not a stable key).</summary>
    public static RateLimitPartition<string> CreateEmailVerificationConfirm(HttpContext context, RateLimitingOptions options) =>
        Create(context, options.EmailVerificationConfirm);

    /// <summary>The resend partition: the <c>sub</c> of the authenticated caller, otherwise the client IP.</summary>
    public static RateLimitPartition<string> CreateEmailVerificationResend(HttpContext context, RateLimitingOptions options) =>
        Window(CallerKey(context), options.EmailVerificationResend);

    private static string CallerKey(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var user = context.User;
        var subject = user.Identity?.IsAuthenticated == true ? user.FindFirst("sub")?.Value : null;
        return subject is { Length: > 0 and <= MaxSubjectLength }
            ? SubjectKeyPrefix + subject
            : IpKeyPrefix + HttpContextClientIpAccessor.GetClientIp(context);
    }

    internal static RateLimitRule RuleFor(string? policyName, RateLimitingOptions options) => policyName switch
    {
        Register => options.Register,
        Login => options.Login,
        Refresh => options.Refresh,
        Google => options.Google,
        RoleManagement => options.RoleManagement,
        AccountDeletion => options.AccountDeletion,
        AccountDeletionInfo => options.AccountDeletionInfo,
        EmailVerificationConfirm => options.EmailVerificationConfirm,
        EmailVerificationResend => options.EmailVerificationResend,
        _ => options.Refresh,
    };

    private static RateLimitPartition<string> Create(HttpContext context, RateLimitRule rule) =>
        Window(HttpContextClientIpAccessor.GetClientIp(context), rule);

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
