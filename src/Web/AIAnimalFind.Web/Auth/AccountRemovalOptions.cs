using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// What Web tells about the automatic removal of never-verified accounts where no account is known: on <c>/register</c> and <c>/privacy</c>
/// (<c>AccountRemoval</c> section, FEAT-040, ADR-0043). Contains no secret. The number must equal <c>UnverifiedRemoval:Period</c> in days of Auth's
/// <c>appsettings.json</c>; a test compares the two files, so both are changed together. No page asks Auth for it.
/// </summary>
internal sealed class AccountRemovalOptions
{
    public const string SectionName = "AccountRemoval";
    public const string PeriodDaysKey = SectionName + ":PeriodDays";

    /// <summary>The shortest period Auth accepts, in days.</summary>
    public const int MinDays = 3;

    /// <summary>The longest period Auth accepts, in days.</summary>
    public const int MaxDays = 30;

    /// <summary>The period in whole days; <c>0</c> means "the rule is not told" (the register page and the privacy page then say nothing about it).</summary>
    public int PeriodDays { get; set; }

    /// <summary>Whether the rule is told on the register and the privacy page.</summary>
    public bool IsTold => PeriodDays > 0;
}

/// <summary>Validates <see cref="AccountRemovalOptions"/>. Messages name only the configuration key, never its value.</summary>
internal sealed class AccountRemovalOptionsValidator : IValidateOptions<AccountRemovalOptions>
{
    public ValidateOptionsResult Validate(string? name, AccountRemovalOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.PeriodDays == 0 || options.PeriodDays is >= AccountRemovalOptions.MinDays and <= AccountRemovalOptions.MaxDays
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"{AccountRemovalOptions.PeriodDaysKey} must be 0 (not told) or between {AccountRemovalOptions.MinDays} and {AccountRemovalOptions.MaxDays}.");
    }
}
