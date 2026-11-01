namespace Auth.Api.Features.EmailVerification;

/// <summary>Opens a verification link: the token from the link, sent in the body so it never appears in a URL, a header or a log.</summary>
/// <param name="Token">The 43-character base64url token of the link. Example: AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA</param>
public sealed record ConfirmEmailVerificationRequest(string? Token);
