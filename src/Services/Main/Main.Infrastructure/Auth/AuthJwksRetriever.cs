using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Main.Infrastructure.Auth;

/// <summary>
/// Builds the "configuration" a JwtBearer handler needs from Auth's JWKS document: the signing keys and nothing else (Auth publishes no
/// OpenID discovery document). Only keys with an id are kept, because a token is matched to its key by <c>kid</c>. The document comes
/// from the <see cref="IDocumentRetriever"/> that <c>ConfigurationManager</c> passes in (<see cref="AuthJwksDocumentRetriever"/>).
/// </summary>
public sealed class AuthJwksRetriever : IConfigurationRetriever<OpenIdConnectConfiguration>
{
    public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(string address, IDocumentRetriever retriever, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(retriever);

        var document = await retriever.GetDocumentAsync(address, cancel);
        return Parse(document);
    }

    /// <summary>Reads a JWKS document into a configuration that holds its signing keys.</summary>
    internal static OpenIdConnectConfiguration Parse(string document)
    {
        JsonWebKeySet keySet;
        try
        {
            keySet = new JsonWebKeySet(document);
        }
        catch (ArgumentException exception)
        {
            throw new AuthKeysUnavailableException("The signing keys of the Auth service are not a valid key set.", exception);
        }

        var configuration = new OpenIdConnectConfiguration();
        foreach (var key in keySet.GetSigningKeys().Where(key => !string.IsNullOrEmpty(key.KeyId)))
        {
            configuration.SigningKeys.Add(key);
        }

        return configuration.SigningKeys.Count > 0
            ? configuration
            : throw new AuthKeysUnavailableException("The Auth service published no usable signing key.");
    }
}
