namespace Auth.Api.Features.EmailVerification;

/// <summary>The outcome of a resend request that was accepted.</summary>
/// <param name="Result"><c>Sent</c> when a new link was sent, <c>AlreadyVerified</c> when the address is verified already (no mail).</param>
public sealed record ResendEmailVerificationResponse(string Result);
