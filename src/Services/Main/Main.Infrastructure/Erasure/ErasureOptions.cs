using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Erasure;

/// <summary>
/// How the photo-folder retrier of Main behaves (<c>Erasure</c> section, FEAT-010). Contains no secret. The values come from
/// <c>appsettings.json</c>; a missing or invalid value stops the start naming only the key.
/// </summary>
public sealed class ErasureOptions
{
    public const string SectionName = "Erasure";
    public const string RetryBackoffKey = SectionName + ":RetryBackoff";
    public const string WarnAfterKey = SectionName + ":WarnAfter";
    public const string ErrorAfterKey = SectionName + ":ErrorAfter";

    /// <summary>The 30-day guarantee of the story: <see cref="ErrorAfter"/> must stay below it.</summary>
    public static readonly TimeSpan Guarantee = TimeSpan.FromDays(30);

    /// <summary>Waits between attempts, one step per failed attempt; the last step repeats (the retrier never gives up). 1 to 10 steps, ascending.</summary>
    public TimeSpan[] RetryBackoff { get; set; } = [];

    /// <summary>A folder pending for longer than this is logged as a warning.</summary>
    public TimeSpan WarnAfter { get; set; } = TimeSpan.FromDays(7);

    /// <summary>A folder pending for longer than this is logged as an error (the 30-day guarantee is at risk).</summary>
    public TimeSpan ErrorAfter { get; set; } = TimeSpan.FromDays(25);

    /// <summary>The wait after the failed attempt number <paramref name="failedAttempts"/> (1 = the first failure).</summary>
    public TimeSpan BackoffAfter(int failedAttempts)
    {
        var index = Math.Clamp(failedAttempts - 1, 0, RetryBackoff.Length - 1);
        return RetryBackoff[index];
    }
}

/// <summary>Validates <see cref="ErasureOptions"/>. Messages name only the configuration key, never its value.</summary>
public sealed class ErasureOptionsValidator : IValidateOptions<ErasureOptions>
{
    private const int MaxSteps = 10;

    public ValidateOptionsResult Validate(string? name, ErasureOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        var steps = options.RetryBackoff;
        if (steps is null || steps.Length < 1 || steps.Length > MaxSteps)
        {
            failures.Add($"{ErasureOptions.RetryBackoffKey} must have between 1 and {MaxSteps} steps.");
        }
        else
        {
            if (steps.Any(step => step <= TimeSpan.Zero))
            {
                failures.Add($"{ErasureOptions.RetryBackoffKey} steps must be positive.");
            }

            for (var index = 1; index < steps.Length; index++)
            {
                if (steps[index] <= steps[index - 1])
                {
                    failures.Add($"{ErasureOptions.RetryBackoffKey} steps must be ascending.");
                    break;
                }
            }
        }

        if (options.WarnAfter <= TimeSpan.Zero)
        {
            failures.Add($"{ErasureOptions.WarnAfterKey} must be positive.");
        }

        if (options.ErrorAfter <= options.WarnAfter)
        {
            failures.Add($"{ErasureOptions.ErrorAfterKey} must be greater than {ErasureOptions.WarnAfterKey}.");
        }

        if (options.ErrorAfter >= ErasureOptions.Guarantee)
        {
            failures.Add($"{ErasureOptions.ErrorAfterKey} must be less than 30 days.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
