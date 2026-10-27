using System.Security.Claims;
using Main.Infrastructure.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Main.Api.Hosting;

/// <summary>
/// The second JwtBearer scheme, <c>Internal</c> (FEAT-010, ADR-0021), for calls from Auth to Main's internal routes. It validates the
/// same way as the user scheme (same issuer, the same cached key set of Auth, RS256, <c>typ=at+jwt</c>, <c>kid</c> match only) but with
/// its own audience, <c>Jwt:InternalAudience</c>. A user token (audience <c>aianimalfind-api</c>) therefore never passes here and an
/// internal token never passes the user scheme.
/// </summary>
internal static class InternalAuthentication
{
    /// <summary>The name of the scheme.</summary>
    internal const string Scheme = "Internal";

    /// <summary>The scope claim the erase call needs.</summary>
    internal const string ErasureScope = "users.erase";

    /// <summary>The claim that carries the scopes (a space-separated list, RFC 9068).</summary>
    internal const string ScopeClaim = "scope";

    /// <summary>The validation rules of the scheme: the rules of the user scheme with the internal audience.</summary>
    internal static TokenValidationParameters CreateValidationParameters(MainJwtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return AuthenticationSetup.CreateValidationParameters(options, options.InternalAudience);
    }
}

/// <summary>The requirement of the <c>InternalErasure</c> policy: the caller is the configured internal service and holds one scope.</summary>
/// <param name="Scope">The scope the token must carry.</param>
internal sealed record InternalCallerRequirement(string Scope) : IAuthorizationRequirement;

/// <summary>
/// Succeeds only for a token whose single <c>sub</c> is the configured internal caller (<c>Jwt:InternalCaller</c>, <c>service:auth</c>) and
/// whose <c>scope</c> claim lists the required scope. Anything else fails: a valid internal token for another service or without the
/// scope is answered 403.
/// </summary>
internal sealed class InternalCallerHandler(IOptions<MainJwtOptions> options) : AuthorizationHandler<InternalCallerRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, InternalCallerRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        var caller = options.Value.InternalCaller;
        var subjects = context.User.FindAll(CurrentUser.SubjectClaim).Take(2).ToList();
        var isCaller = !string.IsNullOrEmpty(caller) && subjects.Count == 1 && string.Equals(subjects[0].Value, caller, StringComparison.Ordinal);

        if (isCaller && HasScope(context.User, requirement.Scope))
        {
            context.Succeed(requirement);
        }
        else
        {
            context.Fail();
        }

        return Task.CompletedTask;
    }

    private static bool HasScope(ClaimsPrincipal principal, string scope) =>
        principal.FindAll(InternalAuthentication.ScopeClaim)
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Contains(scope, StringComparer.Ordinal);
}
