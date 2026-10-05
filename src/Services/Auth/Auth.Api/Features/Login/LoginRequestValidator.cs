using Auth.Infrastructure.Identity;
using FluentValidation;

namespace Auth.Api.Features.Login;

/// <summary>
/// Login input rules: both fields are required, the email is at most 254 characters and the password at most 128 characters. Nothing here depends on
/// whether an account exists, so a <c>400</c> never hints at it.
/// </summary>
internal sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(request => request.Email)
            .NotEmpty().WithMessage("Email is required.")
            .MaximumLength(EmailNormalizer.MaxLength).WithMessage("Email must be at most 254 characters.");

        RuleFor(request => request.Password)
            .NotEmpty().WithMessage("Password is required.")
            .MaximumLength(PasswordRules.MaxLength).WithMessage(PasswordRules.TooLongMessage);
    }
}
