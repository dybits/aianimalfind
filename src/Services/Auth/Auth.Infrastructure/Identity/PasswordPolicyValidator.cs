using Microsoft.AspNetCore.Identity;

namespace Auth.Infrastructure.Identity;

/// <summary>
/// Defence in depth: enforces the password policy inside Identity as well as in the request validator.
/// The minimum length is enforced by <c>IdentityOptions.Password.RequiredLength</c>.
/// </summary>
public sealed class PasswordPolicyValidator : IPasswordValidator<AppUser>
{
    /// <summary>Error code: password longer than <see cref="PasswordRules.MaxLength"/>.</summary>
    public const string TooLongCode = "PasswordTooLong";

    /// <summary>Error code: password without a letter.</summary>
    public const string RequiresLetterCode = "PasswordRequiresLetter";

    /// <summary>Error code: password without a digit.</summary>
    public const string RequiresDigitCode = "PasswordRequiresDigit";

    /// <summary>Error code: password equals the email address.</summary>
    public const string SameAsEmailCode = "PasswordSameAsEmail";

    public Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user, string? password)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (password is null)
        {
            return Task.FromResult(IdentityResult.Failed(new IdentityError { Code = "PasswordRequired", Description = "Password is required." }));
        }

        var errors = new List<IdentityError>();

        if (password.Length > PasswordRules.MaxLength)
        {
            errors.Add(new IdentityError { Code = TooLongCode, Description = PasswordRules.TooLongMessage });
        }

        if (!PasswordRules.HasLetter(password))
        {
            errors.Add(new IdentityError { Code = RequiresLetterCode, Description = PasswordRules.RequiresLetterMessage });
        }

        if (!PasswordRules.HasDigit(password))
        {
            errors.Add(new IdentityError { Code = RequiresDigitCode, Description = PasswordRules.RequiresDigitMessage });
        }

        if (PasswordRules.IsSameAsEmail(password, user.Email) || PasswordRules.IsSameAsEmail(password, user.UserName))
        {
            errors.Add(new IdentityError { Code = SameAsEmailCode, Description = PasswordRules.SameAsEmailMessage });
        }

        return Task.FromResult(errors.Count == 0 ? IdentityResult.Success : IdentityResult.Failed([.. errors]));
    }
}
