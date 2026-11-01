namespace Auth.Api.Features.EmailVerification;

/// <summary>The outcome of opening a verification link that was accepted.</summary>
/// <param name="Result"><c>Verified</c> when this call confirmed the address, <c>AlreadyVerified</c> when it was confirmed before.</param>
public sealed record ConfirmEmailVerificationResponse(string Result);
