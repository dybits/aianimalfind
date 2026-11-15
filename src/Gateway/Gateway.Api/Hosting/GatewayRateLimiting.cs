using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Gateway.Api.Hosting;

/// <summary>
/// The rate limiter of the gateway: two named sliding-window policies, both per client IP, nothing queued. A route names its policy in
/// the <c>ReverseProxy</c> configuration (<c>RateLimiterPolicy</c>). A rejected request is answered here with 429 and never reaches a
/// service.
/// </summary>
internal static partial class GatewayRateLimiting
{
    /// <summary>The policy of the Main routes.</summary>
    public const string General = "gateway-general";

    /// <summary>The policy of the Auth routes (a lower limit: sign-in, registration and token calls).</summary>
    public const string Auth = "gateway-auth";

    internal const string IpKeyPrefix = "ip:";
    internal const string UnknownIp = "unknown";

    /// <summary>Every value a route may carry in <c>RateLimiterPolicy</c>.</summary>
    internal static readonly IReadOnlySet<string> Known = new HashSet<string>(StringComparer.Ordinal) { General, Auth };

    public static IServiceCollection AddGatewayRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GatewayRateLimitingOptions>()
            .Bind(configuration.GetSection(GatewayRateLimitingOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<GatewayRateLimitingOptions>, GatewayRateLimitingOptionsValidator>();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = WriteRejectionAsync;
            options.AddPolicy(General, context => CreatePartition(General, context, Settings(context).General));
            options.AddPolicy(Auth, context => CreatePartition(Auth, context, Settings(context).Auth));
        });

        return services;
    }

    /// <summary>One partition per policy and client IP, so the two policies never share a counter.</summary>
    internal static RateLimitPartition<string> CreatePartition(string policy, HttpContext context, GatewayRateLimitRule rule)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(rule);

        return RateLimitPartition.GetSlidingWindowLimiter(
            PartitionKey(policy, context),
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = rule.PermitLimit,
                Window = rule.Window,
                SegmentsPerWindow = rule.Segments,
                QueueLimit = 0,
                AutoReplenishment = true,
            });
    }

    /// <summary>The partition key: the policy name and the client IP.</summary>
    internal static string PartitionKey(string policy, HttpContext context) => $"{policy}:{IpKeyPrefix}{ClientIp(context)}";

    /// <summary>
    /// The client IP of the request (IPv4-mapped IPv6 addresses become IPv4), or <c>unknown</c>. Behind Web the forwarded-headers
    /// middleware has already replaced the connection address with the browser address, for trusted proxies only.
    /// </summary>
    internal static string ClientIp(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var address = context.Connection.RemoteIpAddress;
        if (address is null)
        {
            return UnknownIp;
        }

        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4().ToString() : address.ToString();
    }

    /// <summary>A sliding-window lease carries no wait time, so one segment of the window is the honest upper bound.</summary>
    internal static TimeSpan RetryAfter(GatewayRateLimitRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        return TimeSpan.FromTicks(Math.Max(TimeSpan.TicksPerSecond, rule.Window.Ticks / Math.Max(1, rule.Segments)));
    }

    internal static async ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var httpContext = context.HttpContext;
        var policy = httpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName ?? "unknown";
        var settings = Settings(httpContext);
        var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var fromLease) && fromLease > TimeSpan.Zero
            ? fromLease
            : RetryAfter(policy == Auth ? settings.Auth : settings.General);

        var logger = httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Gateway.Api.RateLimiting");
        LogRateLimited(logger, policy);

        await GatewayProblems.WriteTooManyRequestsAsync(httpContext, retryAfter);
    }

    private static GatewayRateLimitingOptions Settings(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<GatewayRateLimitingOptions>>().Value;

    [LoggerMessage(EventId = 9002, Level = LogLevel.Information, Message = "A request was rejected by the rate-limit policy {Policy}.")]
    private static partial void LogRateLimited(ILogger logger, string policy);
}
