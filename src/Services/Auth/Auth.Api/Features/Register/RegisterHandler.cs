using Auth.Api.Hosting;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.UnverifiedRemoval;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Auth.Api.Features.Register;

/// <summary>
/// Creates an account with the role <c>User</c> and nothing else: the role is assigned here, never taken from the
/// request. The account and its role are saved in one transaction, so a failure between the two steps leaves nothing
/// behind. Duplicate emails (also a lost race at the unique index) give <c>409</c>; Identity's own password and email
/// rules are a second line of defence behind the request validator.
/// </summary>
internal sealed partial class RegisterHandler(
    UserManager<AppUser> userManager,
    ITransactionRunner transactions,
    IUniqueConstraintDetector uniqueConstraints,
    TimeProvider timeProvider,
    AuthAudit audit,
    ILogger<RegisterHandler> logger,
    IEmailVerificationService verification,
    IOptions<UnverifiedRemovalOptions> removal)
{
    private static readonly string[] _assignedRoles = [RoleNames.User];

    public async Task<Results<Created<RegisterResponse>, ValidationProblem, ProblemHttpResult>> HandleAsync(
        RegisterRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var email = EmailNormalizer.Normalize(request.Email);
        Results<Created<RegisterResponse>, ValidationProblem, ProblemHttpResult>? failure = null;
        RegisterResponse? response = null;

        try
        {
            await transactions.RunAsync(
                async _ =>
                {
                    failure = null;
                    response = null;

                    var createdAt = timeProvider.GetUtcNow();
                    var user = new AppUser { UserName = email, Email = email, CreatedAt = createdAt };

                    // FEAT-040: the moment is stored in the registration transaction, from the setting of today and never recomputed later.
                    // "Off" stores none, which means "never removed". Google sign-up and the bootstrap admin never come through here.
                    if (removal.Value.Mode != UnverifiedRemovalMode.Off)
                    {
                        user.RemovalDueAt = UnverifiedRemovalRule.DueAtFor(createdAt, removal.Value.Period);
                    }

                    var created = await userManager.CreateAsync(user, request.Password!);
                    if (!created.Succeeded)
                    {
                        failure = MapFailure(created, email);
                        return false;
                    }

                    if (!await TryAssignUserRoleAsync(user))
                    {
                        failure = Problems.ServerError();
                        return false;
                    }

                    response = new RegisterResponse(user.Id, email, _assignedRoles, user.CreatedAt, VerificationEmailOutcome.NotSent);
                    return true;
                },
                cancellationToken);
        }
        catch (DbUpdateException exception) when (uniqueConstraints.IsUniqueViolation(exception))
        {
            // Two registrations with the same email passed Identity's check at the same time; the unique index decided.
            audit.RegistrationRejectedDuplicate(email);
            return Problems.EmailTaken();
        }

        if (failure is not null)
        {
            return failure;
        }

        audit.UserRegistered(response!.Id, email);

        // The account is committed. The verification mail is best effort (BR-8): whatever happens there, the registration succeeded.
        response = response with { VerificationEmail = await TrySendVerificationAsync(response.Id, cancellationToken) };

        // No Location header (there is no endpoint to fetch an account by id) and no token: the client logs in next.
        return TypedResults.Created((string?)null, response);
    }

    /// <summary>Issues and sends the first verification link after the commit. Only the caller's own cancellation escapes; only the user id and the exception type are logged.</summary>
    private async Task<VerificationEmailOutcome> TrySendVerificationAsync(Guid userId, CancellationToken cancellationToken)
    {
        try
        {
            var result = await verification.IssueAsync(userId, EmailVerificationOrigin.Registration, cancellationToken);
            return result.Status == EmailVerificationIssueStatus.Sent ? VerificationEmailOutcome.Sent : VerificationEmailOutcome.NotSent;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // By design: a failing mail path must never fail a registration that is already committed.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            EmailVerificationLog.MailPathFailed(logger, userId, exception.GetType().Name);
            return VerificationEmailOutcome.NotSent;
        }
    }

    private Results<Created<RegisterResponse>, ValidationProblem, ProblemHttpResult> MapFailure(IdentityResult result, string email)
    {
        if (result.Errors.Any(error => error.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName)))
        {
            audit.RegistrationRejectedDuplicate(email);
            return Problems.EmailTaken();
        }

        var fieldErrors = new Dictionary<string, List<string>>();
        foreach (var error in result.Errors)
        {
            var field = FieldOf(error.Code);
            if (field is null)
            {
                LogUnexpectedIdentityFailure(logger, error.Code);
                return Problems.ServerError();
            }

            if (!fieldErrors.TryGetValue(field, out var messages))
            {
                fieldErrors[field] = messages = [];
            }

            messages.Add(error.Description);
        }

        return TypedResults.ValidationProblem(fieldErrors.ToDictionary(pair => pair.Key, pair => pair.Value.Distinct().ToArray()));
    }

    private static string? FieldOf(string code) => code switch
    {
        _ when code.StartsWith("Password", StringComparison.Ordinal) => "password",
        nameof(IdentityErrorDescriber.InvalidEmail) or nameof(IdentityErrorDescriber.InvalidUserName) => "email",
        _ => null,
    };

    /// <summary>
    /// Assigns the User role. A role that cannot be assigned makes the operation roll back (the account is not kept);
    /// a database exception propagates and rolls back as well.
    /// </summary>
    private async Task<bool> TryAssignUserRoleAsync(AppUser user)
    {
        string failure;
        try
        {
            var assigned = await userManager.AddToRoleAsync(user, RoleNames.User);
            if (assigned.Succeeded)
            {
                return true;
            }

            failure = string.Join(',', assigned.Errors.Select(error => error.Code));
        }
        catch (InvalidOperationException exception)
        {
            // The store throws when the role does not exist (the seed is part of the migration).
            failure = exception.GetType().Name;
        }

        LogRoleAssignmentFailed(logger, user.Id, failure);
        return false;
    }

    [LoggerMessage(EventId = 3001, Level = LogLevel.Error, Message = "Assigning the User role failed; the registration was rolled back. UserId={UserId} Failure={Failure}")]
    private static partial void LogRoleAssignmentFailed(ILogger logger, Guid userId, string failure);

    [LoggerMessage(EventId = 3002, Level = LogLevel.Error, Message = "Creating the account failed with an unexpected Identity error. Code={Code}")]
    private static partial void LogUnexpectedIdentityFailure(ILogger logger, string code);
}
