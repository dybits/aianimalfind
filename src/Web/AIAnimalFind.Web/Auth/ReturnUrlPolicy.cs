using System.Text.RegularExpressions;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The only place that decides where Web may send a person after sign-in (BR-8, design section 7.4): a relative path inside
/// this app, never an absolute URL, a protocol-relative URL or a script URL. Anything else, and any page that must not be a
/// landing page (the sign-in pages and the BFF endpoints), becomes <see cref="DefaultPath"/>. Pure.
/// </summary>
internal static partial class ReturnUrlPolicy
{
    /// <summary>Where a person lands when there is no safe return URL.</summary>
    public const string DefaultPath = "/account";

    /// <summary>The longest return URL accepted.</summary>
    public const int MaxLength = 2048;

    /// <summary>Paths that are never a return target (compared without query, fragment, trailing slash and case).</summary>
    internal static readonly IReadOnlySet<string> DeniedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "/login",
        "/register",
        "/account/logout",
        "/account/google",
        "/error",
    };

    /// <summary>
    /// The confirm POSTs of a contact request (FEAT-011): they exist only as POSTs, so a person coming back from sign-in by GET would meet a 405.
    /// The page of the request (and its confirm step) is the way back instead.
    /// </summary>
    [GeneratedRegex(
        @"^/my/contact-requests/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/(accept|decline|withdraw)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex ContactAnswerPath();

    /// <summary>Returns the candidate when it is a safe in-app path, otherwise <see cref="DefaultPath"/>.</summary>
    public static string Resolve(string? candidate) => IsAllowed(candidate) ? candidate! : DefaultPath;

    /// <summary>True when the candidate is a safe in-app path that may be a landing page.</summary>
    public static bool IsAllowed(string? candidate)
    {
        if (string.IsNullOrEmpty(candidate) || candidate.Length > MaxLength || !IsSafeShape(candidate))
        {
            return false;
        }

        if (IsDenied(candidate))
        {
            return false;
        }

        if (!Uri.TryCreate(candidate, UriKind.Relative, out _))
        {
            return false;
        }

        // A browser may decode once more; the decoded form has to be just as safe (/%2F%2Fevil, /%5Cevil, /%6Cogin).
        // Only the path is decoded: a query may legitimately carry encoded spaces, but it never decides where the browser goes.
        string decoded;
        try
        {
            decoded = Uri.UnescapeDataString(PathOf(candidate));
        }
        catch (UriFormatException)
        {
            return false;
        }

        return IsSafeShape(decoded) && !IsDenied(decoded);
    }

    private static string PathOf(string value)
    {
        var end = value.IndexOfAny(['?', '#']);
        return end < 0 ? value : value[..end];
    }

    private static bool IsSafeShape(string value)
    {
        if (value.Length == 0 || value[0] != '/')
        {
            return false;
        }

        if (value.Length > 1 && value[1] is '/' or '\\')
        {
            return false;
        }

        foreach (var character in value)
        {
            if (character == '\\' || char.IsControl(character) || char.IsWhiteSpace(character))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDenied(string value)
    {
        var path = PathOf(value);
        if (path.Length > 1 && path[^1] == '/')
        {
            path = path[..^1];
        }

        return DeniedPaths.Contains(path) || ContactAnswerPath().IsMatch(path);
    }
}
