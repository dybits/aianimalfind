using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;

namespace Main.Api.Hosting;

/// <summary>
/// The caller as the access token describes it: the account id (<c>sub</c>) and the account email (<c>email</c>). Owner rules compare
/// the id with the author of a listing; the email is the author snapshot Main keeps (ADR-0012). Claims are read by their JWT names
/// because inbound claim mapping is off.
/// </summary>
internal sealed record CurrentUser(Guid Id, string? Email)
{
    internal const string SubjectClaim = "sub";
    internal const string EmailClaim = "email";
    internal const int MaxEmailLength = 254;

    /// <summary>
    /// Reads the caller. Fails (the endpoint answers 401) when the principal is not authenticated, when <c>sub</c> is missing, appears
    /// more than once or is not a non-empty GUID, and, with <paramref name="requireEmail"/>, when there is no usable <c>email</c>.
    /// </summary>
    public static bool TryGet(ClaimsPrincipal? principal, bool requireEmail, [NotNullWhen(true)] out CurrentUser? user)
    {
        user = null;
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var subjects = principal.FindAll(SubjectClaim).Take(2).ToList();
        if (subjects.Count != 1 || !Guid.TryParse(subjects[0].Value, out var id) || id == Guid.Empty)
        {
            return false;
        }

        var email = principal.FindFirst(EmailClaim)?.Value?.Trim();
        if (string.IsNullOrEmpty(email) || email.Length > MaxEmailLength)
        {
            email = null;
        }

        if (requireEmail && email is null)
        {
            return false;
        }

        user = new CurrentUser(id, email);
        return true;
    }

    /// <summary>The account id of an optional bearer token, for endpoints that serve everyone but recognise the author; <see langword="null"/> for a visitor.</summary>
    public static Guid? IdOrNull(ClaimsPrincipal? principal) =>
        TryGet(principal, requireEmail: false, out var user) ? user.Id : null;
}
