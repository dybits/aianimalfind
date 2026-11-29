namespace AIAnimalFind.Migrator.Model;

/// <summary>The three databases in their fixed order. The order matters: it is the order migrations are applied and reported.</summary>
internal static class DatabaseNames
{
    public const string Auth = "auth";
    public const string Main = "main";
    public const string Ai = "ai";

    public static readonly IReadOnlyList<string> All = [Auth, Main, Ai];

    /// <summary>
    /// Parses a comma separated list. Every name must be one of the three databases; the result is in the fixed order and without duplicates.
    /// Returns an error text (no value echoed beyond the first bad token's length-bounded text) when the list is invalid.
    /// </summary>
    public static bool TryParse(string? csv, out IReadOnlyList<string> databases, out string? error)
    {
        databases = [];
        error = null;
        if (string.IsNullOrWhiteSpace(csv))
        {
            error = "no databases given; expected a subset of auth,main,ai";
            return false;
        }

        var requested = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in csv.Split(',', StringSplitOptions.TrimEntries))
        {
            if (!All.Contains(token, StringComparer.Ordinal))
            {
                error = "databases must be a subset of auth,main,ai";
                return false;
            }

            requested.Add(token);
        }

        databases = All.Where(requested.Contains).ToList();
        return true;
    }
}
