using Auth.Infrastructure.Identity;

namespace Auth.Infrastructure.Tokens;

/// <summary>Issues signed access tokens.</summary>
public interface IAccessTokenIssuer
{
    /// <summary>Issues a 15-minute (configurable) RS256 JWT for the user with the given roles.</summary>
    AccessToken Issue(AppUser user, IReadOnlyCollection<string> roles);
}
