using Microsoft.IdentityModel.Tokens;

namespace Auth.Infrastructure.Google;

/// <summary>
/// Google's published signing keys (the JWKS behind the OpenID Connect discovery document). The only place that talks to
/// Google; everything else is validated offline against these cached keys, so there is no Google call per request.
/// </summary>
public interface IGoogleSigningKeySource
{
    /// <summary>
    /// The current keys: cached, fetched on first use and again when they are older than the automatic refresh interval; the
    /// last good set is kept when Google cannot be reached. Throws when there are no keys at all (first use while Google is
    /// unreachable).
    /// </summary>
    Task<IReadOnlyCollection<SecurityKey>> GetKeysAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Fetches the keys <b>now and awaits the result</b>, because a token named a key that is not cached (Google rotated). The
    /// caller validates again with the returned keys. The source limits how often this really goes to Google (one fetch per five
    /// minutes however many unknown key ids arrive, so a flood of them cannot force fetches); within that interval, or when
    /// Google cannot be reached, the last good keys are returned unchanged. Throws only when there are no keys at all.
    /// </summary>
    Task<IReadOnlyCollection<SecurityKey>> RefreshKeysAsync(CancellationToken cancellationToken);
}
