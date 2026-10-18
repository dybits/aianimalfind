using System.Security.Claims;
using Main.Application.Abstractions;
using Main.Application.Observability;
using Main.Infrastructure.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Main.Api.Hosting.Authorization;

/// <summary>
/// The requirement of the <c>Moderator</c> policy (ADR-0012 section 2): the caller holds the Moderator or Admin role in the token
/// (a cheap pre-check, no Auth call for anyone else) <b>and</b> Auth confirms the role now, so a revoked Moderator is refused at once
/// although the token stays valid for up to 15 minutes.
/// </summary>
internal sealed class CurrentStaffRoleRequirement : IAuthorizationRequirement
{
}

/// <summary>The claim and role names of staff, and the token pre-check shared by the policy and the staff views.</summary>
internal static class StaffRoles
{
    internal const string RoleClaim = "role";
    internal const string Moderator = "Moderator";
    internal const string Admin = "Admin";

    /// <summary>True when the token names the Moderator or the Admin role (Admin includes Moderator, ADR-0010). Says nothing about the present.</summary>
    public static bool TokenSaysStaff(ClaimsPrincipal? principal) =>
        principal?.Identity?.IsAuthenticated == true
        && principal.HasClaim(claim => claim.Type == RoleClaim && claim.Value is Moderator or Admin);

    /// <summary>
    /// True when the token names a staff role <b>and</b> Auth confirms it now. A caller with another token role never reaches Auth; when
    /// Auth cannot be asked the answer is false (public endpoints then show the public shape).
    /// </summary>
    public static async Task<bool> IsCurrentStaffAsync(ClaimsPrincipal? principal, ICurrentStaffRoleChecker checker, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(checker);

        return TokenSaysStaff(principal) && await checker.CheckAsync(cancellationToken) == StaffRoleCheck.Staff;
    }
}

/// <summary>Succeeds when the token names a staff role and Auth confirms it. Any other caller fails without an Auth call (the token pre-check).</summary>
internal sealed class CurrentStaffRoleHandler(ICurrentStaffRoleChecker checker) : AuthorizationHandler<CurrentStaffRoleRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, CurrentStaffRoleRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!StaffRoles.TokenSaysStaff(context.User))
        {
            context.Fail();
            return;
        }

        if (await checker.CheckAsync((context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None) == StaffRoleCheck.Staff)
        {
            context.Succeed(requirement);
            return;
        }

        context.Fail();
    }
}

/// <summary>
/// Turns a refused authorization into the right problem: <b>503 <c>role-check-unavailable</c></b> (with <c>Retry-After: 30</c>) when Auth
/// could not be asked - the staff action fails closed, the person is told to try again - and a <b>403</b> problem otherwise (audit log
/// 8504 with the subject and the route template only). Everything else (the 401 challenge, success) is the framework's default.
/// </summary>
internal sealed class StaffUnavailableResultHandler(ILogger<StaffUnavailableResultHandler> logger) : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (!authorizeResult.Forbidden || !policy.Requirements.OfType<CurrentStaffRoleRequirement>().Any())
        {
            // Every other denial (and every success or challenge) is the framework's default, not a moderation denial.
            await _default.HandleAsync(next, context, policy, authorizeResult);
            return;
        }

        NoStoreFilter.Apply(context.Response.Headers);

        if (context.Items.TryGetValue(CurrentStaffRoleChecker.ItemKey, out var checkedRole) && checkedRole is StaffRoleCheck.Unavailable)
        {
            var unavailable = MainProblems.Unavailable(MainProblems.RoleCheckUnavailableCode);
            unavailable.Problem.ProblemDetails.Extensions[ProblemDetailsSetup.TraceIdKey] = ProblemDetailsSetup.TraceId(context);
            await unavailable.ExecuteAsync(context);
            return;
        }

        var subject = context.User.FindFirst(CurrentUser.SubjectClaim)?.Value ?? "unknown";
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "unknown";
        MainLog.ModerationAccessDenied(logger, subject.Length <= 64 ? subject : "unknown", route);

        var forbidden = MainProblems.Forbidden();
        forbidden.ProblemDetails.Extensions[ProblemDetailsSetup.TraceIdKey] = ProblemDetailsSetup.TraceId(context);
        await forbidden.ExecuteAsync(context);
    }
}
