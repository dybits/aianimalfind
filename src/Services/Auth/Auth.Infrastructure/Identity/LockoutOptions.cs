using System.ComponentModel.DataAnnotations;
using Auth.Infrastructure.Options;

namespace Auth.Infrastructure.Identity;

/// <summary>Account lockout settings, bound from the <c>Lockout</c> configuration section (US-6).</summary>
public sealed class LockoutOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Lockout";

    /// <summary>Consecutive failed logins that lock the account.</summary>
    [Range(1, 100)]
    public int MaxFailedAttempts { get; set; } = 5;

    /// <summary>How long a locked account stays locked.</summary>
    [PositiveTimeSpan]
    public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(15);
}
