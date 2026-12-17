using System.Buffers.Text;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;

namespace AIAnimalFind.Web.Auth;

/// <summary>What <c>SignInAsync</c> needs: the principal and the properties with the stored tokens.</summary>
/// <param name="Principal">The signed-in user (claims <c>sub</c>, <c>email</c>, <c>role</c>, <c>sid</c>).</param>
/// <param name="Properties">Persistent, with the absolute session end and the stored tokens.</param>
internal sealed record SessionTicket(ClaimsPrincipal Principal, AuthenticationProperties Properties);

/// <summary>
/// Builds the content of the session cookie (design section 5.1). It takes no sign-in method and the ticket has no "method"
/// claim: a password account, a Google account or an account with both look the same (PR C seam).
/// </summary>
internal sealed class SessionTicketFactory(TimeProvider time)
{
    private const int SessionIdBytes = 16;

    /// <summary>The absolute end of the session: now plus the seconds Auth reports (14 days after sign-in).</summary>
    public DateTimeOffset AbsoluteEnd(AuthTokenPair tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        return time.GetUtcNow().AddSeconds(tokens.RefreshTokenExpiresInSeconds);
    }

    /// <summary>A new ticket for a new sign-in (new <c>sid</c>).</summary>
    public SessionTicket Create(AuthTokenPair tokens, AuthMe me, DateTimeOffset absoluteEnd)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(me);

        var now = time.GetUtcNow();
        var properties = CreateProperties(tokens, now, absoluteEnd);
        return new SessionTicket(CreatePrincipal(me, NewSessionId()), properties);
    }

    /// <summary>The principal for an account: <c>sub</c>, <c>email</c>, the roles, the session id, whether the address is verified and, for an unverified one, the removal moment.</summary>
    public static ClaimsPrincipal CreatePrincipal(AuthMe me, string sessionId)
    {
        ArgumentNullException.ThrowIfNull(me);
        ArgumentException.ThrowIfNullOrEmpty(sessionId);

        var claims = new List<Claim>
        {
            new(SessionCookie.SubjectClaim, me.Id.ToString("D", CultureInfo.InvariantCulture)),
            new(SessionCookie.EmailClaim, me.Email),
            new(SessionCookie.SessionIdClaim, sessionId),
            new(SessionCookie.EmailVerifiedClaim, me.EmailVerified ? "true" : "false"),
        };
        claims.AddRange(me.Roles.Select(role => new Claim(SessionCookie.RoleClaim, role)));

        // FEAT-040: the moment (never the number of days) only for an address that is not verified; a verified person has none in the cookie.
        if (!me.EmailVerified && me.AccountRemovalDueAt is { } removalDueAt)
        {
            claims.Add(new Claim(SessionCookie.RemovalDueClaim, removalDueAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)));
        }

        var identity = new ClaimsIdentity(claims, SessionCookie.Scheme, SessionCookie.EmailClaim, SessionCookie.RoleClaim);
        return new ClaimsPrincipal(identity);
    }

    /// <summary>Persistent properties that end at <paramref name="absoluteEnd"/>, with the tokens stored.</summary>
    public static AuthenticationProperties CreateProperties(AuthTokenPair tokens, DateTimeOffset now, DateTimeOffset absoluteEnd)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        var properties = new AuthenticationProperties
        {
            IsPersistent = true,
            AllowRefresh = true,
            IssuedUtc = now,
            ExpiresUtc = absoluteEnd,
        };
        properties.StoreTokens(Tokens(tokens, now));
        return properties;
    }

    /// <summary>The three stored tokens of a pair; the access token carries its own expiry.</summary>
    public static IEnumerable<AuthenticationToken> Tokens(AuthTokenPair tokens, DateTimeOffset now) =>
    [
        new AuthenticationToken { Name = SessionCookie.AccessTokenName, Value = tokens.AccessToken },
        new AuthenticationToken
        {
            Name = SessionCookie.AccessTokenExpiresAtName,
            Value = now.AddSeconds(tokens.ExpiresInSeconds).ToString("o", CultureInfo.InvariantCulture),
        },
        new AuthenticationToken { Name = SessionCookie.RefreshTokenName, Value = tokens.RefreshToken },
    ];

    /// <summary>16 random bytes as base64url (22 characters): the refresh coordination key and log correlation id.</summary>
    public static string NewSessionId() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(SessionIdBytes));
}
