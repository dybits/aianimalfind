using System.Text.Json.Serialization;
using Auth.Infrastructure.Roles;

namespace Auth.Api.Features.Users;

/// <summary>
/// A user as an Admin sees them in the lookup. There is deliberately no password hash, security stamp, lockout state or token
/// member: the response cannot leak what the type does not have.
/// </summary>
/// <param name="Id">The account id (GUID); use it for the grant and revoke operations.</param>
/// <param name="Email">The account email address (lower case).</param>
/// <param name="Roles">The roles held now, least to most privileged.</param>
/// <param name="StaffEligibility">
/// Whether the account's email is proven, so it can be granted Moderator or Admin. <c>Eligible</c>: verified with our link, confirmed
/// by an operator, or from a Google sign-in that Google vouches for (Gmail, or the account's own Workspace domain).
/// <c>EmailNotVerified</c>: the verification link was never opened. <c>GoogleEmailNotAuthoritative</c>: created with Google from an
/// address Google does not vouch for.
/// </param>
/// <param name="SignInMethods">How the account can sign in: <c>password</c>, <c>google</c> or both.</param>
/// <param name="CreatedAt">When the account was created (UTC).</param>
public sealed record UserSummaryResponse(
    Guid Id,
    string Email,
    IReadOnlyList<string> Roles,
    [property: JsonConverter(typeof(JsonStringEnumConverter<StaffEligibility>))] StaffEligibility StaffEligibility,
    IReadOnlyList<string> SignInMethods,
    DateTimeOffset CreatedAt);
