namespace Auth.Infrastructure.Erasure;

/// <summary>
/// How Auth tells Main to erase a deleted account and how it retries (<c>Erasure</c> section, FEAT-010, ADR-0021). Contains no
/// secret: the service token is signed with the key Auth already holds (<c>Jwt--SigningKey--PrivateKeyPem</c>). A missing or invalid
/// value stops the start naming only the key.
/// </summary>
public sealed class ErasureOptions
{
    public const string SectionName = "Erasure";
    public const string MainBaseUrlKey = SectionName + ":MainBaseUrl";
    public const string ServiceTokenAudienceKey = SectionName + ":ServiceTokenAudience";
    public const string ServiceTokenSubjectKey = SectionName + ":ServiceTokenSubject";
    public const string ServiceTokenLifetimeKey = SectionName + ":ServiceTokenLifetime";
    public const string MainCallTimeoutKey = SectionName + ":MainCallTimeout";
    public const string RetryBackoffKey = SectionName + ":RetryBackoff";
    public const string WarnAfterKey = SectionName + ":WarnAfter";
    public const string ErrorAfterKey = SectionName + ":ErrorAfter";

    /// <summary>The 30-day guarantee of the story: <see cref="ErrorAfter"/> must stay below it.</summary>
    public static readonly TimeSpan Guarantee = TimeSpan.FromDays(30);

    /// <summary>The base address of Main (absolute https; <c>http://localhost</c> only in Development).</summary>
    public string? MainBaseUrl { get; set; }

    /// <summary>The single <c>aud</c> of the service token (Main's internal audience). Must differ from <c>Jwt:Audience</c>.</summary>
    public string? ServiceTokenAudience { get; set; }

    /// <summary>The <c>sub</c> of the service token: the configured caller identity that Main's <c>Jwt:InternalCaller</c> expects.</summary>
    public string? ServiceTokenSubject { get; set; } = "service:auth";

    /// <summary>How long a service token lives (30 seconds to 5 minutes; default 60 seconds).</summary>
    public TimeSpan ServiceTokenLifetime { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>The longest the inline call to Main may take (2 to 30 seconds).</summary>
    public TimeSpan MainCallTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Waits between attempts, one step per failed attempt; the last step repeats (the retrier never gives up). 1 to 10 steps, ascending.</summary>
    public TimeSpan[] RetryBackoff { get; set; } = [];

    /// <summary>A delivery pending for longer than this is logged as a warning.</summary>
    public TimeSpan WarnAfter { get; set; } = TimeSpan.FromDays(7);

    /// <summary>A delivery pending for longer than this is logged as an error (the 30-day guarantee is at risk).</summary>
    public TimeSpan ErrorAfter { get; set; } = TimeSpan.FromDays(25);

    /// <summary>The wait after the failed attempt number <paramref name="failedAttempts"/> (1 = the first failure).</summary>
    public TimeSpan BackoffAfter(int failedAttempts)
    {
        var index = Math.Clamp(failedAttempts - 1, 0, RetryBackoff.Length - 1);
        return RetryBackoff[index];
    }
}
