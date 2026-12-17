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

    /// <summary>The scope claim the removal-check call needs (FEAT-040). It cannot erase, and <see cref="ErasureScope"/> cannot ask.</summary>
    internal const string RemovalCheckScope = "users.removal-check";

    /// <summary>
    /// The claim that binds the service token to one user: its value must equal the <c>{userId}</c> of the route (SEC-F10A-01). The name stays
    /// <c>erase_user</c> for both routes; it means "the user this token is for".
    /// </summary>
    internal const string EraseUserClaim = "erase_user";

    /// <summary>The unique id of the service token; required (no replay cache: 60 s lifetime + 30 s skew, bound to one user).</summary>
    internal const string TokenIdClaim = "jti";

    /// <summary>The route value the token is bound to.</summary>
    internal const string RouteUserKey = "userId";

    /// <summary>The tolerated clock difference of the internal scheme; the tokens live 60 s, so it is tighter than the user scheme.</summary>
    internal static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    /// <summary>The claim that carries the scopes (a space-separated list, RFC 9068).</summary>
    internal const string ScopeClaim = "scope";

    /// <summary>The validation rules of the scheme: the rules of the user scheme with the internal audience.</summary>
    internal static TokenValidationParameters CreateValidationParameters(MainJwtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var parameters = AuthenticationSetup.CreateValidationParameters(options, options.InternalAudience);
        parameters.ClockSkew = options.ClockSkew < ClockSkew ? options.ClockSkew : ClockSkew;
        return parameters;
    }
}

/// <summary>The requirement of the <c>InternalErasure</c> policy: the caller is the configured internal service and holds one scope.</summary>
/// <param name="Scope">The scope the token must carry.</param>
internal sealed record InternalCallerRequirement(string Scope) : IAuthorizationRequirement;

/// <summary>
/// Succeeds only for a token whose single <c>sub</c> is the configured internal caller (<c>Jwt:InternalCaller</c>, <c>service:auth</c>) and
/// whose <c>scope</c> claim lists the required scope. The token must also be bound to the route: a <c>jti</c> claim and an
/// <c>erase_user</c> claim whose GUID equals the <c>{userId}</c> of the route (compared after parsing), so a token minted for user A cannot
/// erase user B (SEC-F10A-01). Anything else fails: a valid internal token for another service, without the scope, unbound or bound to
/// another user is answered 403.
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

        if (isCaller && HasScope(context.User, requirement.Scope) && HasTokenId(context.User) && IsBoundToRouteUser(context))
        {
            context.Succeed(requirement);
        }
        else
        {
            context.Fail();
        }

        return Task.CompletedTask;
    }

    private static bool HasTokenId(ClaimsPrincipal principal) =>
        principal.FindAll(InternalAuthentication.TokenIdClaim).Any(claim => !string.IsNullOrWhiteSpace(claim.Value));

    private static bool IsBoundToRouteUser(AuthorizationHandlerContext context)
    {
        if (context.Resource is not HttpContext http
            || !Guid.TryParse(http.GetRouteValue(InternalAuthentication.RouteUserKey)?.ToString(), out var routeUser)
            || routeUser == Guid.Empty)
        {
            return false;
        }

        var bound = context.User.FindAll(InternalAuthentication.EraseUserClaim).Take(2).ToList();
        return bound.Count == 1 && Guid.TryParse(bound[0].Value, out var tokenUser) && tokenUser == routeUser;
    }

    private static bool HasScope(ClaimsPrincipal principal, string scope) =>
        principal.FindAll(InternalAuthentication.ScopeClaim)
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Contains(scope, StringComparer.Ordinal);
}
