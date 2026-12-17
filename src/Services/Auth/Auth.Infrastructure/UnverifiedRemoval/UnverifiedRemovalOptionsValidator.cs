using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>Validates <see cref="UnverifiedRemovalOptions"/>. Messages name only the configuration key, never its value.</summary>
public sealed class UnverifiedRemovalOptionsValidator : IValidateOptions<UnverifiedRemovalOptions>
{
    private const int MaxPerRunLimit = 50;
    private const int StopAboveLimit = 500;

    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, UnverifiedRemovalOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (!Enum.IsDefined(options.Mode))
        {
            failures.Add($"{UnverifiedRemovalOptions.ModeKey} must be Off, Announce or Remove.");
        }

        if (options.Period < UnverifiedRemovalOptions.MinPeriod
            || options.Period > UnverifiedRemovalOptions.MaxPeriod
            || options.Period.Ticks % TimeSpan.TicksPerDay != 0)
        {
            failures.Add($"{UnverifiedRemovalOptions.PeriodKey} must be a whole number of days between 3 and 30.");
        }

        if (options.MaxPerRun is < 1 or > MaxPerRunLimit)
        {
            failures.Add($"{UnverifiedRemovalOptions.MaxPerRunKey} must be between 1 and {MaxPerRunLimit}.");
        }

        if (options.StopAbove is < 1 or > StopAboveLimit)
        {
            failures.Add($"{UnverifiedRemovalOptions.StopAboveKey} must be between 1 and {StopAboveLimit}.");
        }
        else if (options.StopAbove < options.MaxPerRun)
        {
            failures.Add($"{UnverifiedRemovalOptions.StopAboveKey} must not be below {UnverifiedRemovalOptions.MaxPerRunKey}.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
