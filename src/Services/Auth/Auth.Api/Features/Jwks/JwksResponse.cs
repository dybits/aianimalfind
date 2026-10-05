namespace Auth.Api.Features.Jwks;

/// <summary>The public signing keys of Auth as a JSON Web Key Set (RFC 7517). Contains public key material only.</summary>
/// <param name="Keys">One entry per published key.</param>
public sealed record JwksResponse(IReadOnlyList<JsonWebKeyResponse> Keys);

/// <summary>A public RSA signing key (RFC 7517 / RFC 7518).</summary>
/// <param name="Kty">Key type. Always <c>RSA</c>.</param>
/// <param name="Use">Intended use. Always <c>sig</c>.</param>
/// <param name="Alg">Algorithm. Always <c>RS256</c>.</param>
/// <param name="Kid">Key id: the RFC 7638 thumbprint. Matches the <c>kid</c> header of access tokens.</param>
/// <param name="N">RSA modulus, base64url.</param>
/// <param name="E">RSA public exponent, base64url.</param>
public sealed record JsonWebKeyResponse(string Kty, string Use, string Alg, string Kid, string N, string E);
