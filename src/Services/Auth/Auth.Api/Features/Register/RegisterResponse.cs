using System.Text.Json.Serialization;

namespace Auth.Api.Features.Register;

/// <summary>What happened to the verification e-mail that registration tries to send (FEAT-013).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<VerificationEmailOutcome>))]
public enum VerificationEmailOutcome
{
    /// <summary>The mail provider accepted the verification e-mail.</summary>
    Sent = 0,

    /// <summary>No mail was sent (send budget used up, provider failure or timeout). The account exists; the user can request a new link after signing in.</summary>
    NotSent = 1,
}

/// <summary>The created account. It never contains a password, a hash, a token or a verification link.</summary>
/// <param name="Id">The account id (GUID).</param>
/// <param name="Email">The normalised (trimmed, lower-case) email address.</param>
/// <param name="Roles">The roles of the account. Always exactly <c>User</c> after registration.</param>
/// <param name="CreatedAt">When the account was created (UTC).</param>
/// <param name="VerificationEmail"><c>Sent</c> when the verification e-mail was accepted by the mail provider, <c>NotSent</c> otherwise. Registration never fails because of the mail.</param>
public sealed record RegisterResponse(
    Guid Id,
    string Email,
    IReadOnlyList<string> Roles,
    DateTimeOffset CreatedAt,
    VerificationEmailOutcome VerificationEmail);
