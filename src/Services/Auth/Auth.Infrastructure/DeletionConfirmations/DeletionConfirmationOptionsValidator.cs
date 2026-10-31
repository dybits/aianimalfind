using Auth.Infrastructure.Erasure;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>Validates <see cref="DeletionConfirmationOptions"/>. Messages name only the configuration key, never its value.</summary>
public sealed class DeletionConfirmationOptionsValidator : IValidateOptions<DeletionConfirmationOptions>
{
    private const int MaxSteps = 10;

    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, DeletionConfirmationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (options.SendWindow <= TimeSpan.Zero || options.SendWindow > DeletionConfirmationOptions.MaxSendWindow)
        {
            failures.Add($"{DeletionConfirmationOptions.SendWindowKey} must be positive and at most 24 hours.");
        }

        if (options.MaxWaitForErasure <= TimeSpan.Zero || options.MaxWaitForErasure > ErasureOptions.Guarantee)
        {
            failures.Add($"{DeletionConfirmationOptions.MaxWaitForErasureKey} must be positive and at most 30 days.");
        }

        ValidateBackoff(options, failures);

        if (options.LeaseDuration <= DeletionConfirmationOptions.MaxPassDuration || options.LeaseDuration > TimeSpan.FromHours(2))
        {
            failures.Add($"{DeletionConfirmationOptions.LeaseDurationKey} must be longer than the longest pass (10 minutes) and at most 2 hours.");
        }

        if (options.WarnDueAfter <= TimeSpan.Zero)
        {
            failures.Add($"{DeletionConfirmationOptions.WarnDueAfterKey} must be positive.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateBackoff(DeletionConfirmationOptions options, List<string> failures)
    {
        if (options.Backoff is not { Length: > 0 } steps)
        {
            return;
        }

        if (steps.Length > MaxSteps)
        {
            failures.Add($"{DeletionConfirmationOptions.BackoffKey} must have between 1 and {MaxSteps} steps.");
        }

        if (steps.Any(step => step <= TimeSpan.Zero))
        {
            failures.Add($"{DeletionConfirmationOptions.BackoffKey} steps must be positive.");
        }

        for (var index = 1; index < steps.Length; index++)
        {
            if (steps[index] <= steps[index - 1])
            {
                failures.Add($"{DeletionConfirmationOptions.BackoffKey} steps must be ascending.");
                break;
            }
        }
    }
}
