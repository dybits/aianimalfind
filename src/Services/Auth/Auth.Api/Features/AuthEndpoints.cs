using Auth.Api.Features.CurrentUser;
using Auth.Api.Features.Jwks;
using Auth.Api.Features.Login;
using Auth.Api.Features.Logout;
using Auth.Api.Features.Refresh;
using Auth.Api.Features.Register;
using Auth.Api.Hosting;

namespace Auth.Api.Features;

/// <summary>Maps every Auth API endpoint. <c>Program</c> only calls this method.</summary>
internal static class AuthEndpoints
{
    public const string GroupPrefix = "/api/auth";
    public const string Tag = "Auth";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var auth = endpoints.MapGroup(GroupPrefix)
            .WithTags(Tag)
            .WithProblemTraceId();

        auth.MapRegister();
        auth.MapLogin();
        auth.MapRefresh();
        auth.MapLogout();
        auth.MapMe();

        endpoints.MapJwks();

        return endpoints;
    }
}
