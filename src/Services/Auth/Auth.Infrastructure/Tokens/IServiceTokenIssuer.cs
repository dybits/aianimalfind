namespace Auth.Infrastructure.Tokens;

/// <summary>
/// Issues the short-lived service token with which Auth calls Main's internal erasure route (FEAT-010, ADR-0021). It is
/// used only by the erasure dispatcher (<c>IMainErasureDelivery</c>); no endpoint exposes it and no user token can be derived from it.
/// </summary>
public interface IServiceTokenIssuer
{
    /// <summary>
    /// Issues a fresh token for one erase call: single <c>aud</c> = the internal audience, <c>sub</c> = the configured caller,
    /// <c>scope</c> = <c>users.erase</c>, <c>erase_user</c> = <paramref name="erasedUserId"/> (GUID "D") and a unique <c>jti</c>.
    /// </summary>
    string IssueErasureToken(Guid erasedUserId);
}
