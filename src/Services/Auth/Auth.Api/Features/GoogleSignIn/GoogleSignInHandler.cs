using Auth.Api.Features.Login;
using Auth.Api.Hosting;
using Auth.Infrastructure.Accounts;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Google;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Roles;
using Auth.Infrastructure.Tokens;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;

namespace Auth.Api.Features.GoogleSignIn;

/// <summary>
/// Sign-in with a Google ID token (ADR-0009): validate the proof, redeem it once, resolve the account (create, returning,
/// link) and answer with the same token pair as the password login. The order matters:
/// <list type="number">
/// <item>the token is validated offline first; an invalid proof has no side effect at all;</item>
/// <item>only a valid proof is redeemed in the replay ledger (single use, across instances);</item>
/// <item>the account is resolved in one transaction; a refusal is a <c>409</c> and changes nothing;</item>
/// <item>the account is read again, so the tokens carry the stamp and roles of the committed state (a link has just
/// changed the stamp and revoked every earlier session).</item>
/// </list>
/// Every invalid proof is the same generic <c>401</c>; "email not verified" is only told for an otherwise valid token of the
/// caller's own Google account. Lockout is never checked: it guards password guessing only. The reason of a refusal goes to
/// the audit log only, never the token, the nonce verifier or any claim.
/// </summary>
internal sealed class GoogleSignInHandler(
    IGoogleIdTokenValidator tokenValidator,
    IGoogleSignInRedemptionStore redemptions,
    IGoogleAccountService accounts,
    UserManager<AppUser> userManager,
    IUserEntryDetacher entries,
    IAccessTokenIssuer accessTokens,
    IRefreshTokenService refreshTokens,
    AuthAudit audit)
{
    public async Task<Results<Ok<TokenResponse>, ProblemHttpResult, ProblemWithRetryAfter>> HandleAsync(
        GoogleSignInRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        // 1. Offline validation. Nothing is written for a proof that is not valid.
        var proof = await tokenValidator.ValidateAsync(request.IdToken, request.NonceVerifier, cancellationToken);
        switch (proof.Outcome)
        {
            case GoogleIdTokenOutcome.Unavailable:
                audit.GoogleUnavailable();
                return Problems.GoogleUnavailable();

            case GoogleIdTokenOutcome.EmailNotVerified:
                audit.GoogleRejected(GoogleRejectionReason.UnverifiedEmail, userId: null, proof.Email);
                return Problems.GoogleEmailNotVerified();

            case GoogleIdTokenOutcome.Invalid:
                audit.GoogleRejected(proof.Reason ?? GoogleRejectionReason.Malformed);
                return Problems.GoogleSignInFailed();
        }

        // 2. Single use: the second presentation of the same proof, also a concurrent one, is a replay.
        if (!await redemptions.TryRedeemAsync(proof.NonceHash!, proof.RedeemUntil, cancellationToken))
        {
            audit.GoogleRejected(GoogleRejectionReason.Replay, userId: null, proof.Email);
            return Problems.GoogleSignInFailed();
        }

        // 3. The account: create, returning or link.
        var resolution = await accounts.ResolveAsync(proof.Subject!, proof.Email!, proof.EmailAuthoritative, cancellationToken);
        if (!resolution.SignsIn)
        {
            return Refuse(resolution, proof.Email!);
        }

        // 4. Load the account the resolution committed (the context's tracked instance, holding the committed stamp) and read its
        //    roles from the database: the tokens carry that stamp and those roles, not what was read before the link. A stamp
        //    change after this point can only make the new session fail closed at its first rotation.
        var user = await userManager.FindByIdAsync(resolution.UserId!.Value.ToString("D"));
        if (user is null)
        {
            audit.GoogleRejected(GoogleRejectionReason.Conflict, resolution.UserId, proof.Email);
            return Problems.GoogleRaceConflict();
        }

        var roles = await userManager.GetRolesAsync(user);

        // Nothing the resolution left tracked may be saved by the refresh-session transaction below.
        entries.Detach(user);

        var refresh = await refreshTokens.IssueForNewSessionAsync(user.Id, user.SecurityStamp ?? string.Empty, cancellationToken);
        var access = accessTokens.Issue(user, [.. roles]);

        WriteSuccessAudit(resolution, user, refresh.SessionId);
        WriteBootstrapAudit(resolution.Bootstrap, user);
        return TypedResults.Ok(TokenResponse.From(access, refresh));
    }

    private Results<Ok<TokenResponse>, ProblemHttpResult, ProblemWithRetryAfter> Refuse(GoogleAccountResolution resolution, string email)
    {
        switch (resolution.Outcome)
        {
            case GoogleAccountOutcome.SubjectConflict:
                audit.GoogleRejected(GoogleRejectionReason.SubjectConflict, resolution.UserId, email);
                return Problems.GoogleSubjectConflict();

            case GoogleAccountOutcome.LinkNotAllowed:
                audit.GoogleRejected(GoogleRejectionReason.LinkNotAllowed, resolution.UserId, email);
                return Problems.GoogleLinkNotAllowed();

            case GoogleAccountOutcome.InvalidEmail:
                audit.GoogleRejected(GoogleRejectionReason.MissingClaim, userId: null, email);
                return Problems.GoogleSignInFailed();

            default:
                audit.GoogleRejected(GoogleRejectionReason.Conflict, userId: null, email);
                return Problems.GoogleRaceConflict();
        }
    }

    /// <summary>The first-Admin bootstrap decision of this sign-in, audited after the commit (1505 applied, 1506 ignored).</summary>
    private void WriteBootstrapAudit(BootstrapOutcome bootstrap, AppUser user)
    {
        switch (bootstrap.Decision)
        {
            case BootstrapDecision.Applied:
                audit.BootstrapApplied(user.Id, user.Email);
                break;

            case BootstrapDecision.Ignored:
                var reason = bootstrap.IgnoredReason ?? BootstrapIgnoredReason.AdminExists;
                if (reason == BootstrapIgnoredReason.LockTimeout)
                {
                    audit.RoleLockTimeout(RoleOperation.Grant);
                }

                audit.BootstrapIgnored(user.Id, user.Email, reason);
                break;
        }
    }

    private void WriteSuccessAudit(GoogleAccountResolution resolution, AppUser user, Guid sessionId)
    {
        switch (resolution.Outcome)
        {
            case GoogleAccountOutcome.New:
                audit.GoogleRegistered(user.Id, user.Email, sessionId);
                break;

            case GoogleAccountOutcome.Linked:
                audit.GoogleLinked(user.Id, user.Email, resolution.PasswordRemoved, resolution.SessionsRevoked, sessionId);
                break;

            default:
                audit.GoogleSignedIn(user.Id, user.Email, resolution.EmailMatches, sessionId);
                break;
        }
    }
}
