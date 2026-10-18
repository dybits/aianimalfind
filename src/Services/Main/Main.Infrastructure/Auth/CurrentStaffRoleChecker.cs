using Main.Application.Abstractions;
using Main.Application.Observability;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Main.Infrastructure.Auth;

/// <summary>
/// Confirms with Auth that the caller of the running request is a Moderator or an Admin now (ADR-0012 section 2): the bearer token of
/// the request is sent to Auth <c>me</c> and the answer is remembered for the rest of the request only, so one request asks Auth at
/// most once. Auth 401 or roles without a staff role mean <see cref="StaffRoleCheck.NotStaff"/>; no usable answer means
/// <see cref="StaffRoleCheck.Unavailable"/>, which callers treat as "unknown": a staff action fails closed, a public read falls back
/// to the public shape.
/// </summary>
public sealed class CurrentStaffRoleChecker(IHttpContextAccessor accessor, IAuthMeClient authMe, ILogger<CurrentStaffRoleChecker> logger) : ICurrentStaffRoleChecker
{
    /// <summary>The <c>HttpContext.Items</c> key of the per-request answer.</summary>
    public const string ItemKey = "Main.StaffRoleCheck";

    internal const string ModeratorRole = "Moderator";
    internal const string AdminRole = "Admin";

    public async Task<StaffRoleCheck> CheckAsync(CancellationToken cancellationToken)
    {
        var http = accessor.HttpContext;
        if (http is null)
        {
            return StaffRoleCheck.NotStaff;
        }

        if (http.Items.TryGetValue(ItemKey, out var cached) && cached is StaffRoleCheck known)
        {
            return known;
        }

        var token = BearerToken(http.Request);
        var answer = token is null
            ? StaffRoleCheck.NotStaff
            : await AskAuthAsync(token, cancellationToken);

        http.Items[ItemKey] = answer;
        return answer;
    }

    /// <summary>The token of an <c>Authorization: Bearer</c> header, or <see langword="null"/>.</summary>
    internal static string? BearerToken(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        return header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? header[prefix.Length..].Trim() : null;
    }

    private async Task<StaffRoleCheck> AskAuthAsync(string token, CancellationToken cancellationToken)
    {
        var result = await authMe.GetRolesAsync(token, cancellationToken);
        switch (result.Outcome)
        {
            case AuthMeOutcome.Roles:
                return result.Roles.Any(role => role is ModeratorRole or AdminRole) ? StaffRoleCheck.Staff : StaffRoleCheck.NotStaff;

            case AuthMeOutcome.Unauthorized:
                return StaffRoleCheck.NotStaff;

            default:
                MainLog.StaffRoleCheckFailed(logger, result.FailureReason ?? "unknown");
                return StaffRoleCheck.Unavailable;
        }
    }
}
