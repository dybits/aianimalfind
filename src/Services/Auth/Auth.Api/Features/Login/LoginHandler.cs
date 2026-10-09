using Auth.Api.Hosting;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Auth.Api.Features.Login;

/// <summary>
/// Email and password login. Every path performs exactly one password-hash verification and every failure is the same
/// static <c>401</c>, so neither the response nor its timing tells an unknown email, an account without a password, a
/// wrong password or a locked account apart (BR-5). <c>SignInManager</c> is not used: it is cookie-centric and returns before hashing when locked.
/// <para>
/// The failed-attempt budget of an account is spent <b>before</b> the password is verified, atomically
/// (<see cref="ILoginAttemptGate"/>): a burst of parallel guesses cannot verify more passwords than the budget allows,
/// and a correct password is re-checked against the lock when its attempt is cleared.
/// </para>
/// <para>
/// The paths cost different amounts of database work, so every 200 and 401 is held until
/// <see cref="LoginOptions.MinResponseDuration"/> has passed since the request reached the handler: the duration then
/// no longer depends on the outcome. Validation errors (400) are not padded.
/// </para>
/// </summary>
internal sealed partial class LoginHandler(
    UserManager<AppUser> userManager,
    ILoginAttemptGate attempts,
    IUserEntryDetacher entries,
    DummyPasswordHash dummyHash,
    IAccessTokenIssuer accessTokens,
    IRefreshTokenService refreshTokens,
    AuthAudit audit,
    TimeProvider timeProvider,
    IOptions<LoginOptions> options,
    ILogger<LoginHandler> logger)
{
    public async Task<Results<Ok<TokenResponse>, ProblemHttpResult>> HandleAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var startedAt = timeProvider.GetTimestamp();
        var result = await AuthenticateAsync(request, cancellationToken);
        await HoldUntilFloorAsync(startedAt, cancellationToken);
        return result;
    }

    /// <summary>
    /// Waits for the rest of the minimum response time. A login that already took longer gets no extra delay; that is
    /// logged (the floor is too low for this environment) and counted.
    /// </summary>
    private async Task HoldUntilFloorAsync(long startedAt, CancellationToken cancellationToken)
    {
        var floor = options.Value.MinResponseDuration;
        var elapsed = timeProvider.GetElapsedTime(startedAt);

        if (elapsed > floor)
        {
            audit.CountLoginFloorExceeded();
            LogFloorExceeded(logger, (long)elapsed.TotalMilliseconds, (long)floor.TotalMilliseconds);
            return;
        }

        var remaining = floor - elapsed;
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining, timeProvider, cancellationToken);
        }
    }

    private async Task<Results<Ok<TokenResponse>, ProblemHttpResult>> AuthenticateAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        var email = EmailNormalizer.Normalize(request.Email);
        var password = request.Password ?? string.Empty;

        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            dummyHash.Verify(password);
            audit.LoginFailed(null, email, LoginFailureReason.UnknownEmail);
            return Problems.InvalidCredentials();
        }

        // The stamp as it is now, before the password is checked: the refresh session below is bound to it, so a Google link
        // (new stamp, all sessions revoked) that commits between this read and the session creation still kills the session.
        var securityStamp = user.SecurityStamp ?? string.Empty;

        // An account without a password (Google sign-in) takes the path of an unknown email: one dummy verification, the
        // generic 401 and the same floor. It comes before the lock check and before any attempt is reserved, so the
        // response, its duration and the state of the account do not tell it apart (FEAT-003, US-1 scenario 7).
        if (user.PasswordHash is null)
        {
            dummyHash.Verify(password);
            audit.LoginFailed(user.Id, email, LoginFailureReason.NoPassword);
            return Problems.InvalidCredentials();
        }

        // An account that is visibly locked costs no database write.
        if (await userManager.IsLockedOutAsync(user))
        {
            return LockedOut(user, email, password);
        }

        // Spend one attempt atomically before anything is verified. Refused = locked, or the whole budget is already
        // spent by parallel requests: the account counts as locked.
        var reservation = await attempts.TryReserveAsync(user.Id, timeProvider.GetUtcNow(), cancellationToken);
        if (!reservation.Granted)
        {
            return LockedOut(user, email, password);
        }

        if (!await userManager.CheckPasswordAsync(user, password))
        {
            audit.LoginFailed(user.Id, email, LoginFailureReason.WrongPassword);
            if (reservation.LockedByThisAttempt)
            {
                // Exactly one request sets a lock, so exactly one lockout event is written per lockout.
                audit.AccountLockedOut(user.Id, email);
            }

            return Problems.InvalidCredentials();
        }

        // Correct password: free the budget, unless a parallel request locked the account first.
        if (!await attempts.TryClearAsync(reservation, timeProvider.GetUtcNow(), cancellationToken))
        {
            audit.LoginFailed(user.Id, email, LoginFailureReason.LockedOut);
            return Problems.InvalidCredentials();
        }

        // Nothing the password check may have changed on the entity (for example a rehash) and no stale state may be
        // saved by the refresh-session transaction below.
        entries.Detach(user);

        var roles = await userManager.GetRolesAsync(user);
        var refresh = await refreshTokens.IssueForNewSessionAsync(user.Id, securityStamp, cancellationToken);
        var access = accessTokens.Issue(user, [.. roles]);

        audit.LoginSucceeded(user.Id, email, refresh.SessionId);
        return TypedResults.Ok(TokenResponse.From(access, refresh));
    }

    /// <summary>The locked-account answer: one dummy hash verification (no password check) and the generic 401.</summary>
    private ProblemHttpResult LockedOut(AppUser user, string email, string password)
    {
        dummyHash.Verify(password);
        audit.LoginFailed(user.Id, email, LoginFailureReason.LockedOut);
        return Problems.InvalidCredentials();
    }

    [LoggerMessage(EventId = 3103, Level = LogLevel.Warning, Message = "A login took {ElapsedMs} ms, longer than the minimum response time of {FloorMs} ms; its duration is not hidden. Raise Login:MinResponseDuration if this repeats.")]
    private static partial void LogFloorExceeded(ILogger logger, long elapsedMs, long floorMs);
}
