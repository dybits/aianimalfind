using FluentValidation;

namespace Auth.Api.Features.AccountDeletion;

/// <summary>
/// Input limits only: the password at most 1024 characters, the confirmation word at most 32. Whether the right member was sent for
/// the account (and whether neither or both were) is decided by the deletion service after the last-Admin check, so a <c>400</c> here
/// never reveals which method the account uses.
/// </summary>
internal sealed class DeleteAccountRequestValidator : AbstractValidator<DeleteAccountRequest>
{
    public const int MaxPasswordLength = 1024;
    public const int MaxConfirmationWordLength = 32;

    public DeleteAccountRequestValidator()
    {
        RuleFor(request => request.Password)
            .MaximumLength(MaxPasswordLength).WithMessage($"Password must be at most {MaxPasswordLength} characters.");

        RuleFor(request => request.ConfirmationWord)
            .MaximumLength(MaxConfirmationWordLength).WithMessage($"ConfirmationWord must be at most {MaxConfirmationWordLength} characters.");
    }
}
