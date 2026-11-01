using System.ComponentModel.DataAnnotations;
using Auth.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace Auth.Api.Hosting;

/// <summary>Per-IP rate limits, bound from the <c>RateLimiting</c> section (US-4/S6, US-6).</summary>
internal sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Registrations: 10 per hour per IP.</summary>
    [ValidateObjectMembers]
    public RateLimitRule Register { get; set; } = new() { PermitLimit = 10, Window = TimeSpan.FromHours(1), Segments = 6 };

    /// <summary>Logins: 20 per minute per IP.</summary>
    [ValidateObjectMembers]
    public RateLimitRule Login { get; set; } = new() { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), Segments = 6 };

    /// <summary>Refresh and logout: 30 per minute per IP.</summary>
    [ValidateObjectMembers]
    public RateLimitRule Refresh { get; set; } = new() { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), Segments = 6 };

    /// <summary>Google sign-in (<c>POST /api/auth/google</c>): 20 per minute per IP.</summary>
    [ValidateObjectMembers]
    public RateLimitRule Google { get; set; } = new() { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), Segments = 6 };

    /// <summary>
    /// Role management (grant, revoke, user lookup): 30 per minute per caller. The partition is the <c>sub</c> of the authenticated
    /// caller, or the client IP when the request has no valid token, so throttling follows the Admin and not their address.
    /// </summary>
    [ValidateObjectMembers]
    public RateLimitRule RoleManagement { get; set; } = new() { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), Segments = 6 };

    /// <summary>
    /// Account deletion (<c>POST /api/auth/me/deletion</c>): 10 per 15 minutes per caller. Wrong passwords
    /// are limited separately by the login attempt budget (five, then a 15 minute lock, shared with sign-in).
    /// </summary>
    [ValidateObjectMembers]
    public RateLimitRule AccountDeletion { get; set; } = new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(15), Segments = 6 };

    /// <summary>
    /// Reading what the deletion needs (<c>GET /api/auth/me/deletion</c>): 60 per 15 minutes per caller, a separate counter from the delete call,
    /// because the page reads it on every load and every submit and must not use up the budget of the deletion itself.
    /// </summary>
    [ValidateObjectMembers]
    public RateLimitRule AccountDeletionInfo { get; set; } = new() { PermitLimit = 60, Window = TimeSpan.FromMinutes(15), Segments = 6 };

    /// <summary>Opening a verification link (<c>POST /api/auth/email-verification/confirm</c>, anonymous): 20 per 15 minutes per client IP.</summary>
    [ValidateObjectMembers]
    public RateLimitRule EmailVerificationConfirm { get; set; } = new() { PermitLimit = 20, Window = TimeSpan.FromMinutes(15), Segments = 6 };

    /// <summary>Asking for a new verification link (<c>POST /api/auth/me/email-verification</c>): 10 per 15 minutes per caller, a backstop behind the 60 second cooldown and the hourly cap.</summary>
    [ValidateObjectMembers]
    public RateLimitRule EmailVerificationResend { get; set; } = new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(15), Segments = 6 };
}

/// <summary>One sliding-window rule.</summary>
internal sealed class RateLimitRule
{
    /// <summary>Requests allowed per window.</summary>
    [Range(1, int.MaxValue)]
    public int PermitLimit { get; set; }

    /// <summary>The window length.</summary>
    [PositiveTimeSpan]
    public TimeSpan Window { get; set; }

    /// <summary>Segments the window is divided into.</summary>
    [Range(1, 1000)]
    public int Segments { get; set; }
}
