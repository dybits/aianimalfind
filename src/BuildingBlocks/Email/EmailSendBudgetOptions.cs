using Microsoft.Extensions.Options;

namespace AIAnimalFind.Email;

/// <summary>
/// The send budget of one service (the <c>Email</c> section, keys <c>MaxPerMinute</c> and <c>MaxPerHour</c>; FEAT-011/FEAT-012, ADR-0023, ADR-0024).
/// The Azure-managed ACS domain allows 5 per minute and 10 per hour for the whole subscription, so the services split it by configuration
/// (Main 4 and 8, Auth 1 and 2). Contains no secret. A missing key means the default; an invalid one stops the start naming only the key.
/// </summary>
public sealed class EmailSendBudgetOptions
{
    /// <summary>The configuration section name (shared with the sender options).</summary>
    public const string SectionName = "Email";

    /// <summary>The key of <see cref="MaxPerMinute"/>.</summary>
    public const string MaxPerMinuteKey = SectionName + ":MaxPerMinute";

    /// <summary>The key of <see cref="MaxPerHour"/>.</summary>
    public const string MaxPerHourKey = SectionName + ":MaxPerHour";

    /// <summary>The most e-mails sent in any minute. The default is the safe minimum share of the managed-domain limit; each service sets its own.</summary>
    public int MaxPerMinute { get; set; } = 1;

    /// <summary>The most e-mails sent in any hour. The default is the safe minimum share of the managed-domain limit; each service sets its own.</summary>
    public int MaxPerHour { get; set; } = 2;
}

/// <summary>Validates <see cref="EmailSendBudgetOptions"/>. Messages name only the configuration key, never its value.</summary>
public sealed class EmailSendBudgetOptionsValidator : IValidateOptions<EmailSendBudgetOptions>
{
    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, EmailSendBudgetOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (options.MaxPerMinute is < 1 or > 1000)
        {
            failures.Add($"{EmailSendBudgetOptions.MaxPerMinuteKey} must be between 1 and 1000.");
        }

        if (options.MaxPerHour is < 1 or > 10_000)
        {
            failures.Add($"{EmailSendBudgetOptions.MaxPerHourKey} must be between 1 and 10000.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
