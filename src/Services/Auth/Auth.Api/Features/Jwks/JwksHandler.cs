using Auth.Infrastructure.Tokens;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Auth.Api.Features.Jwks;

/// <summary>Publishes the public verification keys so other services can validate access tokens offline (US-12).</summary>
internal sealed class JwksHandler(ISigningKeyProvider keys)
{
    public Ok<JwksResponse> Handle()
    {
        var published = keys.PublishedKeys
            .Select(key => new JsonWebKeyResponse("RSA", "sig", "RS256", key.KeyId, key.Modulus, key.Exponent))
            .ToList();

        return TypedResults.Ok(new JwksResponse(published));
    }
}
