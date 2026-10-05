using System.ComponentModel.DataAnnotations;
using Auth.Infrastructure.Options;

namespace Auth.Infrastructure.Tokens;

/// <summary>Refresh-token settings, bound from the <c>RefreshTokens</c> configuration section (US-8).</summary>
public sealed class RefreshTokenOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "RefreshTokens";

    /// <summary>The absolute lifetime of a session, counted from login (1 minute to 30 days).</summary>
    [TimeSpanRange("00:01:00", "30.00:00:00")]
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromDays(14);

    /// <summary>Active sessions per user; logging in beyond this revokes the oldest session.</summary>
    [Range(1, 1000)]
    public int MaxActiveSessionsPerUser { get; set; } = 10;
}
