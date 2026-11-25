using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Hosting.ColdStart;

/// <summary>
/// How Web waits for a cold backend (<c>ColdStart</c> section, ADR-0031). After scale-to-zero the apps and the serverless database need up to about
/// 100 seconds; the user-facing calls wait for that instead of failing at once. Contains no secret.
/// </summary>
internal sealed class ColdStartOptions
{
    public const string SectionName = "ColdStart";

    /// <summary>How long a page read waits on a path that may be cold before the page shows "waking up" and a background probe takes over.</summary>
    public TimeSpan NoticeAfter { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>The overall wait of one user action (and of the background probe). Below the 240 s of the platform ingress.</summary>
    public TimeSpan MaxWait { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>How long a successful call keeps the path "warm" (reads then use the normal timeout).</summary>
    public TimeSpan WarmFor { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>How long a probe that gave up is remembered (reads answer "unavailable" at once, without calling Main).</summary>
    public TimeSpan FailedFor { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The pause between two probe attempts and the default pause before the one repeat of a write the gateway did not forward.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(3);
}

/// <summary>Validates <see cref="ColdStartOptions"/>. Messages name only the configuration key, never its value.</summary>
internal sealed class ColdStartOptionsValidator : IValidateOptions<ColdStartOptions>
{
    public ValidateOptionsResult Validate(string? name, ColdStartOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        const string Section = ColdStartOptions.SectionName;

        if (options.NoticeAfter < TimeSpan.FromSeconds(1) || options.NoticeAfter > TimeSpan.FromSeconds(30) || options.NoticeAfter >= options.MaxWait)
        {
            failures.Add($"{Section}:NoticeAfter must be between 1 and 30 seconds and below {Section}:MaxWait.");
        }

        if (options.MaxWait < TimeSpan.FromSeconds(30) || options.MaxWait >= TimeSpan.FromSeconds(240))
        {
            failures.Add($"{Section}:MaxWait must be between 30 seconds and 4 minutes (exclusive).");
        }

        if (options.WarmFor < TimeSpan.FromSeconds(10) || options.WarmFor > TimeSpan.FromMinutes(10))
        {
            failures.Add($"{Section}:WarmFor must be between 10 seconds and 10 minutes.");
        }

        if (options.FailedFor < TimeSpan.FromSeconds(5) || options.FailedFor > TimeSpan.FromSeconds(300))
        {
            failures.Add($"{Section}:FailedFor must be between 5 and 300 seconds.");
        }

        if (options.RetryDelay < TimeSpan.FromSeconds(1) || options.RetryDelay > TimeSpan.FromSeconds(30))
        {
            failures.Add($"{Section}:RetryDelay must be between 1 and 30 seconds.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
