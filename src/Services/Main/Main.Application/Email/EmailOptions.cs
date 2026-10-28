using Microsoft.Extensions.Options;

namespace Main.Application.Email;

/// <summary>
/// How the e-mail dispatcher of Main behaves (the throttle and the retry, FEAT-011, ADR-0023). Same <c>Email</c> section as the sender
/// options of the block. Contains no secret. Every key is optional: a missing one means the default; an invalid one stops the start
/// naming only the key.
/// </summary>
public sealed class EmailOptions
{
    /// <summary>The configuration section name (shared with the sender options).</summary>
    public const string SectionName = "Email";

    public const string MaxPerMinuteKey = SectionName + ":MaxPerMinute";
    public const string MaxPerHourKey = SectionName + ":MaxPerHour";
    public const string BackoffKey = SectionName + ":Backoff";
    public const string LeaseDurationKey = SectionName + ":LeaseDuration";

    /// <summary>The waits after a failed attempt when <see cref="Backoff"/> is not configured: 1 min, 5 min, 30 min, 2 h, 6 h, 12 h.</summary>
    public static readonly IReadOnlyList<TimeSpan> DefaultBackoff =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(6), TimeSpan.FromHours(12)];

    /// <summary>The most e-mails sent in any minute (the Azure-managed ACS domain allows 5 per minute for the whole subscription).</summary>
    public int MaxPerMinute { get; set; } = 5;

    /// <summary>The most e-mails sent in any hour (the Azure-managed ACS domain allows 10 per hour for the whole subscription).</summary>
    public int MaxPerHour { get; set; } = 10;

    /// <summary>Waits between attempts, one step per failed attempt; the last step repeats. 1 to 10 steps, ascending. Empty or missing means <see cref="DefaultBackoff"/>.</summary>
    public TimeSpan[]? Backoff { get; set; }

    /// <summary>How long a claimed row stays hidden from other dispatchers; a crashed dispatcher's claim simply runs out.</summary>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>The steps in use.</summary>
    public IReadOnlyList<TimeSpan> BackoffSteps => Backoff is { Length: > 0 } configured ? configured : DefaultBackoff;

    /// <summary>The wait after the failed attempt number <paramref name="failedAttempts"/> (1 = the first failure).</summary>
    public TimeSpan BackoffAfter(int failedAttempts)
    {
        var steps = BackoffSteps;
        return steps[Math.Clamp(failedAttempts - 1, 0, steps.Count - 1)];
    }
}

/// <summary>Validates <see cref="EmailOptions"/>. Messages name only the configuration key, never its value.</summary>
public sealed class EmailOptionsValidator : IValidateOptions<EmailOptions>
{
    private const int MaxSteps = 10;

    public ValidateOptionsResult Validate(string? name, EmailOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (options.MaxPerMinute is < 1 or > 1000)
        {
            failures.Add($"{EmailOptions.MaxPerMinuteKey} must be between 1 and 1000.");
        }

        if (options.MaxPerHour is < 1 or > 10_000)
        {
            failures.Add($"{EmailOptions.MaxPerHourKey} must be between 1 and 10000.");
        }

        if (options.Backoff is { Length: > 0 } steps)
        {
            if (steps.Length > MaxSteps)
            {
                failures.Add($"{EmailOptions.BackoffKey} must have between 1 and {MaxSteps} steps.");
            }

            if (steps.Any(step => step <= TimeSpan.Zero))
            {
                failures.Add($"{EmailOptions.BackoffKey} steps must be positive.");
            }

            for (var index = 1; index < steps.Length; index++)
            {
                if (steps[index] <= steps[index - 1])
                {
                    failures.Add($"{EmailOptions.BackoffKey} steps must be ascending.");
                    break;
                }
            }
        }

        if (options.LeaseDuration < TimeSpan.FromMinutes(1) || options.LeaseDuration > TimeSpan.FromHours(1))
        {
            failures.Add($"{EmailOptions.LeaseDurationKey} must be between 1 minute and 1 hour.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
