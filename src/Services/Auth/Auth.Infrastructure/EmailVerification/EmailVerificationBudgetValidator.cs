using AIAnimalFind.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.EmailVerification;

/// <summary>
/// Start-up check across two option blocks (SEC-013-01): one account's hourly cap must not exceed the whole process send budget, otherwise
/// a single account could use every hourly send. The budget is read from configuration (default when the key is absent) rather than through
/// <see cref="IOptions{TOptions}"/>, so an invalid budget is reported once, by its own validator. Messages name only the configuration keys.
/// </summary>
public sealed class EmailVerificationBudgetValidator(IConfiguration configuration) : IValidateOptions<EmailVerificationOptions>
{
    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, EmailVerificationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var raw = configuration[EmailSendBudgetOptions.MaxPerHourKey];
        var budget = raw is null ? new EmailSendBudgetOptions().MaxPerHour : int.TryParse(raw, out var parsed) ? parsed : 0;

        // An unreadable or out-of-range process budget is reported by its own validator; it is not repeated here.
        return budget >= 1 && options.MaxPerHour > budget
            ? ValidateOptionsResult.Fail($"{EmailVerificationOptions.MaxPerHourKey} must not exceed {EmailSendBudgetOptions.MaxPerHourKey}.")
            : ValidateOptionsResult.Success;
    }
}
