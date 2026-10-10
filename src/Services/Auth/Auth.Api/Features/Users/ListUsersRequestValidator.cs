using Auth.Infrastructure.Identity;
using FluentValidation;

namespace Auth.Api.Features.Users;

/// <summary>
/// The rules of the admin user lookup (US-10): an email prefix of 3 to 254 characters (after the same normalisation as emails),
/// a role that exists, a page of at least 1 and a page size of 1 to 50. Field names in the errors are <c>email</c>, <c>role</c>,
/// <c>page</c> and <c>pageSize</c>.
/// </summary>
internal sealed class ListUsersRequestValidator : AbstractValidator<ListUsersRequest>
{
    private static readonly string[] _roles = [RoleNames.User, RoleNames.Moderator, RoleNames.Admin];

    public ListUsersRequestValidator()
    {
        When(request => request.Email is not null, () =>
        {
            RuleFor(request => request.Email!)
                .Must(email => EmailNormalizer.Normalize(email).Length >= ListUsersRequest.MinEmailLength)
                    .WithMessage($"Email must be at least {ListUsersRequest.MinEmailLength} characters.")
                .Must(email => EmailNormalizer.Normalize(email).Length <= EmailNormalizer.MaxLength)
                    .WithMessage($"Email must be at most {EmailNormalizer.MaxLength} characters.");
        });

        When(request => request.Role is not null, () =>
        {
            RuleFor(request => request.Role!)
                .Must(role => _roles.Contains(role, StringComparer.Ordinal))
                    .WithMessage("Role must be User, Moderator or Admin.");
        });

        When(request => request.Page is not null, () =>
        {
            RuleFor(request => request.Page!.Value)
                .InclusiveBetween(1, ListUsersRequest.MaxPage)
                    .WithMessage($"Page must be between 1 and {ListUsersRequest.MaxPage}.")
                    .OverridePropertyName(nameof(ListUsersRequest.Page));
        });

        When(request => request.PageSize is not null, () =>
        {
            RuleFor(request => request.PageSize!.Value)
                .InclusiveBetween(1, ListUsersRequest.MaxPageSize)
                    .WithMessage($"PageSize must be between 1 and {ListUsersRequest.MaxPageSize}.")
                    .OverridePropertyName(nameof(ListUsersRequest.PageSize));
        });
    }
}
