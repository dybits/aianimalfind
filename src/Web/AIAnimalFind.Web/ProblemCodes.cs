using System.Text.RegularExpressions;

namespace AIAnimalFind.Web;

/// <summary>Reads the stable problem code out of a problem type of Auth or Main (one rule for both typed clients).</summary>
internal static partial class ProblemCodes
{
    /// <summary>The prefix of the problem types of Auth and Main; the rest is the stable code.</summary>
    internal const string Prefix = "https://aianimalfind.dev/problems/";

    private const int MaxCodeLength = 64;

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex StableCode();

    /// <summary>The stable code in a problem type, or <see langword="null"/> for anything else (an RFC link, a foreign type).</summary>
    internal static string? CodeOf(string? type)
    {
        if (type is null || !type.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var code = type[Prefix.Length..];
        return code.Length <= MaxCodeLength && StableCode().IsMatch(code) ? code : null;
    }
}
