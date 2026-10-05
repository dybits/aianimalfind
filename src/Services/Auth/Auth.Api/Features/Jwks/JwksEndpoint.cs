using Auth.Api.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Features.Jwks;

internal static class JwksEndpoint
{
    public const string Route = "/.well-known/jwks.json";
    public const string Name = "GetJwks";
    internal static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);

    private const string Description =
        "Returns the public RSA keys that verify Auth's access tokens, as a JSON Web Key Set. " +
        "Other services cache the document and validate tokens offline; match the key by the token's 'kid' header. " +
        "The response contains public key material only and may be cached for five minutes.";

    public static IEndpointRouteBuilder MapJwks(this IEndpointRouteBuilder endpoints)
    {
        // AllowAnonymous (US-12): public verification keys are public by design; the private key never leaves Auth.
        endpoints.MapGet(Route, ([FromServices] JwksHandler handler) => handler.Handle())
            .WithName(Name)
            .WithTags("Keys")
            .WithSummary("Public signing keys (JWKS)")
            .WithDescription(Description)
            .Produces<JwksResponse>(StatusCodes.Status200OK)
            .AllowAnonymous()
            .WithPublicCache(CacheDuration);

        return endpoints;
    }
}
