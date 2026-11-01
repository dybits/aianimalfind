using Auth.Api.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Features.Register;

internal static class RegisterEndpoint
{
    public const string Route = "/register";
    public const string Name = "Register";

    private const string Description =
        "Creates an account with the role User. The email is trimmed and stored in lower case; an address that is already " +
        "registered (compared case-insensitively) gives 409. The password must have 10-128 characters with at least one " +
        "letter and one digit and must not equal the email. No token is issued: call POST /api/auth/login next. " +
        "The account starts unverified; registration also sends a verification link by email in the same request (at most 5 seconds) " +
        "and reports it in verificationEmail: Sent, or NotSent when the mail could not be sent now (the registration still succeeds; " +
        "the user can request a new link after signing in). " +
        "Role fields in the body are ignored. Registration is limited to 10 requests per hour per client IP (429). " +
        "The response is sent with Cache-Control: no-store.";

    public static RouteGroupBuilder MapRegister(this RouteGroupBuilder group)
    {
        // AllowAnonymous (BR-3): signing up is the one thing a visitor without an account must be able to do.
        group.MapPost(Route, (RegisterRequest request, [FromServices] RegisterHandler handler, CancellationToken cancellationToken) =>
                handler.HandleAsync(request, cancellationToken))
            .WithName(Name)
            .WithSummary("Register with email and password")
            .WithDescription(Description)
            .Produces<RegisterResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Register)
            .WithNoStore()
            .WithBodyValidation<RouteHandlerBuilder, RegisterRequest>();

        return group;
    }
}
