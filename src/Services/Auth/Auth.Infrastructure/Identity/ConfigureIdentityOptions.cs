using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Identity;

/// <summary>
/// Applies the Auth policy to ASP.NET Core Identity: unique email, password length 10 (letter/digit rules live in
/// <see cref="PasswordPolicyValidator"/>), and lockout from <see cref="LockoutOptions"/>.
/// </summary>
internal sealed class ConfigureIdentityOptions(IOptions<LockoutOptions> lockout) : IConfigureOptions<IdentityOptions>
{
    public void Configure(IdentityOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.User.RequireUniqueEmail = true;

        // The user name is the email address; an empty list switches off Identity's character allow-list,
        // which would reject valid addresses (for example with an apostrophe).
        options.User.AllowedUserNameCharacters = string.Empty;

        options.Password.RequiredLength = PasswordRules.MinLength;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;

        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = lockout.Value.MaxFailedAttempts;
        options.Lockout.DefaultLockoutTimeSpan = lockout.Value.Duration;
    }
}
