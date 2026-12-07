using System.Text.RegularExpressions;

namespace AiAnalysis.Application.Matching;

/// <summary>The colour families of the trait-conflict rule (FEAT-032, ADR-0042). A colour word maps to a set of them.</summary>
[Flags]
public enum ColourFamily
{
    None = 0,
    White = 1,
    Cream = 2,
    Golden = 4,
    Tan = 8,
    Red = 16,
    Brown = 32,
    Black = 64,
    Grey = 128,
}

/// <summary>
/// The fixed colour-word table and the family compatibility of the trait-conflict rule (pure, FEAT-032 architecture 8.3). Words are matched
/// case-insensitively, phrases first, then single words; modifiers (<c>light</c>, <c>dark</c>, ...) are ignored. A word that is not in the table
/// (a pattern word such as <c>tabby</c>, or anything unknown) maps to nothing and therefore never raises a conflict.
/// </summary>
public static partial class ColourFamilies
{
    private static readonly (string Phrase, ColourFamily Family)[] _phrases =
    [
        ("off-white", ColourFamily.White),
        ("off white", ColourFamily.White),
        ("light golden", ColourFamily.Cream),
        ("light brown", ColourFamily.Tan),
        ("dark brown", ColourFamily.Brown),
        ("salt and pepper", ColourFamily.Grey),
    ];

    private static readonly Dictionary<string, ColourFamily> _words = Build();

    private static readonly HashSet<string> _modifiers = new(StringComparer.Ordinal) { "light", "dark", "pale", "deep", "bright", "and", "with" };

    /// <summary>Every compatible pair of different families (symmetric); a family is always compatible with itself.</summary>
    private static readonly (ColourFamily A, ColourFamily B)[] _compatible =
    [
        (ColourFamily.White, ColourFamily.Cream),
        (ColourFamily.White, ColourFamily.Grey),
        (ColourFamily.Cream, ColourFamily.Golden),
        (ColourFamily.Cream, ColourFamily.Tan),
        (ColourFamily.Cream, ColourFamily.Red),
        (ColourFamily.Golden, ColourFamily.Tan),
        (ColourFamily.Golden, ColourFamily.Red),
        (ColourFamily.Tan, ColourFamily.Red),
        (ColourFamily.Tan, ColourFamily.Brown),
        (ColourFamily.Red, ColourFamily.Brown),
        (ColourFamily.Brown, ColourFamily.Black),
        (ColourFamily.Brown, ColourFamily.Grey),
        (ColourFamily.Grey, ColourFamily.Black),
    ];

    /// <summary>The families of a colour value ("reddish brown" is Red and Brown); <see cref="ColourFamily.None"/> when no word is known.</summary>
    public static ColourFamily Of(string? colour)
    {
        if (string.IsNullOrWhiteSpace(colour))
        {
            return ColourFamily.None;
        }

        var text = colour.Trim().ToLowerInvariant();
        var result = ColourFamily.None;
        foreach (var (phrase, family) in _phrases)
        {
            if (text.Contains(phrase, StringComparison.Ordinal))
            {
                result |= family;
                text = text.Replace(phrase, " ", StringComparison.Ordinal);
            }
        }

        foreach (var word in WordSplit().Split(text))
        {
            if (word.Length == 0 || _modifiers.Contains(word))
            {
                continue;
            }

            if (_words.TryGetValue(word, out var family))
            {
                result |= family;
            }
        }

        return result;
    }

    /// <summary>Whether some family of <paramref name="a"/> is the same as, or compatible with, some family of <paramref name="b"/>.</summary>
    public static bool AreCompatible(ColourFamily a, ColourFamily b)
    {
        if ((a & b) != ColourFamily.None)
        {
            return true;
        }

        foreach (var (first, second) in _compatible)
        {
            if (((a & first) != 0 && (b & second) != 0) || ((a & second) != 0 && (b & first) != 0))
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, ColourFamily> Build()
    {
        var table = new Dictionary<string, ColourFamily>(StringComparer.Ordinal);
        void Add(ColourFamily family, params string[] words)
        {
            foreach (var word in words)
            {
                table[word] = family;
            }
        }

        Add(ColourFamily.White, "white", "snow", "ivory");
        Add(ColourFamily.Cream, "cream", "beige", "buff", "champagne", "wheaten", "wheat", "blond", "blonde");
        Add(ColourFamily.Golden, "golden", "gold", "yellow", "apricot", "honey");
        Add(ColourFamily.Tan, "tan", "fawn", "sandy", "sand", "caramel", "biscuit");
        Add(ColourFamily.Red, "red", "reddish", "ginger", "orange", "rust", "rusty", "copper", "auburn", "mahogany");
        Add(ColourFamily.Brown, "brown", "brownish", "chocolate", "liver", "chestnut", "bronze");
        Add(ColourFamily.Black, "black", "ebony", "jet");
        Add(ColourFamily.Grey, "grey", "gray", "silver", "blue", "slate", "ash", "charcoal", "smoke", "smoky");
        return table;
    }

    [GeneratedRegex("[^a-z]+")]
    private static partial Regex WordSplit();
}
