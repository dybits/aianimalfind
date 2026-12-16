using System.Globalization;
using System.Text.RegularExpressions;
using AIAnimalFind.Web.UnitTests.TestSupport;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-038 T4: the bold file is the Rubik 600 cut declared as weight 700, in three scripts, from this origin only.</summary>
public sealed partial class BoldFontTests
{
    private static readonly string[] _files = ["rubik-latin-600-normal.woff2", "rubik-latin-ext-600-normal.woff2", "rubik-cyrillic-600-normal.woff2"];

    private static string Fonts(string file = "") => Path.Combine(SourceTree.WebProject, "wwwroot", "fonts", file);

    private static string Css() => File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static List<string> Faces() => [.. FacePattern().Matches(Css()).Select(match => match.Value)];

    [Fact]
    [Trait("AC", "FEAT-038/US-4")]
    public void TheOldBoldFile_IsGone_AndNamedNowhere()
    {
        File.Exists(Fonts("rubik-700.woff")).ShouldBeFalse();
        File.Exists(Fonts("rubik-400.woff")).ShouldBeTrue();
        foreach (var path in SourceTree.ShippedFiles().Where(path => !path.EndsWith("BoldFontTests.cs", StringComparison.Ordinal)))
        {
            File.ReadAllText(path).ShouldNotContain("rubik-700", Case.Insensitive, path);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-4")]
    public void ThreeFaces_SayWeight700_AndEachHasAUnicodeRange_AndNoUrlLeavesTheSite()
    {
        var bold = Faces().Where(face => face.Contains("font-weight: 700", StringComparison.Ordinal)).ToList();

        bold.Count.ShouldBe(3);
        bold.ShouldAllBe(face => face.Contains("unicode-range:", StringComparison.Ordinal) && face.Contains("format(\"woff2\")", StringComparison.Ordinal) && face.Contains("font-display: swap", StringComparison.Ordinal));
        foreach (var file in _files)
        {
            bold.Count(face => face.Contains($"url(\"../fonts/{file}\")", StringComparison.Ordinal)).ShouldBe(1);
        }

        Faces().ShouldAllBe(face => !face.Contains("http", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-4")]
    public void TheFontFiles_AreNotEmpty_AndAreWoff2()
    {
        foreach (var file in _files)
        {
            var bytes = File.ReadAllBytes(Fonts(file));
            bytes.Length.ShouldBeGreaterThan(1000, file);
            System.Text.Encoding.ASCII.GetString(bytes, 0, 4).ShouldBe("wOF2", file);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-038/US-4")]
    [InlineData("ĄČĘĖĮŠŲŪŽ ąčęėįšųūž")]
    [InlineData("АБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ абвгдежзийклмнопрстуфхцчшщъыьэюя")]
    [InlineData("Ёё Іі Ўў Єє Її Ґґ")]
    [InlineData("– — … · • € №")]
    [InlineData("ĄĆĘŁŃÓŚŹŻąćęłńóśźż ĀĒĪŪĶĻŅ Vilnius Listings Privacy")]
    public void TheRanges_CoverTheLettersOfTheSite(string text)
    {
        var ranges = Faces().Where(face => face.Contains("font-weight: 700", StringComparison.Ordinal))
            .SelectMany(face => UnicodeRangePattern().Match(face).Groups[1].Value.Split(',', StringSplitOptions.TrimEntries))
            .Select(Parse)
            .ToList();

        foreach (var rune in text.EnumerateRunes().Where(rune => !char.IsWhiteSpace((char)rune.Value)))
        {
            ranges.ShouldContain(range => rune.Value >= range.From && rune.Value <= range.To, $"U+{rune.Value:X4} is in no range");
        }
    }

    private static (int From, int To) Parse(string token)
    {
        var parts = token.Replace("U+", string.Empty, StringComparison.Ordinal).Split('-');
        var from = int.Parse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (from, parts.Length > 1 ? int.Parse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture) : from);
    }

    [GeneratedRegex(@"@font-face \{[^}]*\}")]
    private static partial Regex FacePattern();

    [GeneratedRegex(@"unicode-range:\s*([^;]+);")]
    private static partial Regex UnicodeRangePattern();
}
