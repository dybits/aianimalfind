using Microsoft.AspNetCore.Authentication;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The password and registration flows. Every path that ends in a signed-in session goes through
/// <see cref="CompleteSignInAsync"/>, the one method a later "link Google / set password" feature can reuse (PR C seam).
/// The password is only a parameter of a call: the service keeps no copy and no outcome contains it.
/// </summary>
internal sealed class SignInService(
    IAuthApiClient client,
    SessionTicketFactory tickets,
    ILogger<SignInService> logger) : ISignInService
{
    public async Task<SignInOutcome> SignInWithPasswordAsync(
        HttpContext httpContext,
        string? email,
        string? password,
        string? returnUrl,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var errors = CredentialsValidator.ValidateLogin(email, password);
        if (errors.Count > 0)
        {
            return Fail(SignInMethod.Password, AuthFailure.OfFields(errors), email, traceId: null);
        }

        var trimmedEmail = email!.Trim();
        var login = await client.LoginAsync(trimmedEmail, password!, cancellationToken);
        if (!login.IsSuccess)
        {
            return Fail(SignInMethod.Password, Map(AuthFlow.Login, login.Failure), trimmedEmail, login.Failure.TraceId);
        }

        return await CompleteSignInAsync(httpContext, login.Value, SignInMethod.Password, trimmedEmail, returnUrl, cancellationToken);
    }

    public async Task<SignInOutcome> RegisterAndSignInAsync(
        HttpContext httpContext,
        string? email,
        string? password,
        string? returnUrl,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var errors = CredentialsValidator.ValidateRegistration(email, password);
        if (errors.Count > 0)
        {
            return Fail(SignInMethod.Register, AuthFailure.OfFields(errors), email, traceId: null);
        }

        var trimmedEmail = email!.Trim();
        var registration = await client.RegisterAsync(trimmedEmail, password!, cancellationToken);
        if (!registration.IsSuccess)
        {
            return Fail(SignInMethod.Register, Map(AuthFlow.Register, registration.Failure), trimmedEmail, registration.Failure.TraceId);
        }

        WebLog.AccountRegistered(logger, trimmedEmail);

        // The account exists from here on. Whatever goes wrong next, the person is asked to sign in, never to register again.
        var login = await client.LoginAsync(trimmedEmail, password!, cancellationToken);
        if (!login.IsSuccess)
        {
            WebLog.SignInFailed(logger, SignInMethod.Register, Map(AuthFlow.Login, login.Failure).Kind, login.Failure.TraceId, trimmedEmail);
            return new SignInOutcome.AccountCreatedPleaseSignIn(trimmedEmail);
        }

        var outcome = await CompleteSignInAsync(httpContext, login.Value, SignInMethod.Register, trimmedEmail, returnUrl, cancellationToken);
        if (outcome is SignInOutcome.Failed)
        {
            return new SignInOutcome.AccountCreatedPleaseSignIn(trimmedEmail);
        }

        // A new password account starts unverified: the person lands on the status page, which says whether the mail was sent (FEAT-013).
        return outcome is SignInOutcome.Succeeded
            ? new SignInOutcome.Succeeded(VerificationPaths.StatusPage(registration.Value.VerificationEmailSent))
            : outcome;
    }

    public async Task<SignInOutcome> SignInWithGoogleAsync(
        HttpContext httpContext,
        string idToken,
        string nonceVerifier,
        string? returnUrl,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentException.ThrowIfNullOrEmpty(idToken);
        ArgumentException.ThrowIfNullOrEmpty(nonceVerifier);

        var google = await client.GoogleSignInAsync(idToken, nonceVerifier, cancellationToken);
        if (!google.IsSuccess)
        {
            // The email is unknown until Auth has accepted the proof; the log shows the masked placeholder.
            return Fail(SignInMethod.Google, MapGoogle(google.Failure), email: null, google.Failure.TraceId);
        }

        return await CompleteSignInAsync(httpContext, google.Value, SignInMethod.Google, email: null, returnUrl, cancellationToken);
    }

    /// <summary>
    /// Reads the account with the new access token, builds the ticket and sets the session cookie. When the account cannot be read
    /// the new session is revoked on a best-effort basis and nothing is signed in.
    /// </summary>
    private async Task<SignInOutcome> CompleteSignInAsync(
        HttpContext httpContext,
        AuthTokenPair tokens,
        SignInMethod method,
        string? email,
        string? returnUrl,
        CancellationToken cancellationToken)
    {
        var me = await client.MeAsync(tokens.AccessToken, cancellationToken);
        if (!me.IsSuccess)
        {
            await client.LogoutAsync(tokens.AccessToken, tokens.RefreshToken, cancellationToken);
            return Fail(method, AuthProblemMapper.Map(method == SignInMethod.Google ? AuthFlow.Google : AuthFlow.Login, null), email, me.Failure.TraceId);
        }

        var ticket = tickets.Create(tokens, me.Value, tickets.AbsoluteEnd(tokens));
        await httpContext.SignInAsync(SessionCookie.Scheme, ticket.Principal, ticket.Properties);

        WebLog.SignInSucceeded(logger, method, ticket.Principal.FindFirst(SessionCookie.SessionIdClaim)!.Value, me.Value.Email);
        return new SignInOutcome.Succeeded(ReturnUrlPolicy.Resolve(returnUrl));
    }

    private static AuthFailure Map(AuthFlow flow, AuthCallFailure failure) =>
        AuthProblemMapper.Map(flow, failure.MappableStatus, failure.FieldErrors, failure.RetryAfter);

    /// <summary>
    /// Like <see cref="Map"/>, but a 503 keeps its status (Auth says Google's keys are unreachable, which has its own text);
    /// every other server error and a missing answer still map to the generic text.
    /// </summary>
    private static AuthFailure MapGoogle(AuthCallFailure failure) =>
        AuthProblemMapper.Map(
            AuthFlow.Google,
            failure.Reason == AuthUnavailableReason.ServerError ? failure.StatusCode : failure.MappableStatus,
            failure.FieldErrors,
            failure.RetryAfter,
            failure.GoogleEmailNotVerified);

    private SignInOutcome.Failed Fail(SignInMethod method, AuthFailure failure, string? email, string? traceId)
    {
        WebLog.SignInFailed(logger, method, failure.Kind, traceId, email);
        return new SignInOutcome.Failed(failure);
    }
}
