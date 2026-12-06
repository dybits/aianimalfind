using System.Text;
using AIAnimalFind.Web.UnitTests.TestSupport;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>
/// FEAT-031 US-3 regression guard: every shipped style, script, image and markup file is strictly valid UTF-8 with no U+FFFD. The strict decoder is
/// needed because <see cref="File.ReadAllText(string)"/> turns a stray byte into U+FFFD without a word (the defect that broke the reason glyph in site.css).
/// </summary>
public sealed class WebAssetEncodingTests
{
    private static readonly UTF8Encoding _strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static IEnumerable<string> Files()
    {
        var wwwroot = Path.Combine(SourceTree.WebProject, "wwwroot");
        var assets = Directory.EnumerateFiles(wwwroot, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetExtension(path) is ".css" or ".js" or ".svg")
            .Where(path => !Path.GetRelativePath(wwwroot, path).StartsWith("lib" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        var markup = Directory.EnumerateFiles(SourceTree.WebProject, "*.razor", SearchOption.AllDirectories)
            .Where(path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        return assets.Concat(markup);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-3/S5")]
    public void ShippedAssetsAndMarkup_AreStrictUtf8_WithoutTheReplacementCharacter()
    {
        var files = Files().ToList();
        files.ShouldContain(path => path.EndsWith("site.css", StringComparison.Ordinal));

        var problems = new List<string>();
        foreach (var path in files)
        {
            try
            {
                var text = _strict.GetString(File.ReadAllBytes(path));
                if (text.Contains('�'))
                {
                    problems.Add($"{Path.GetRelativePath(SourceTree.WebProject, path)}: contains U+FFFD");
                }
            }
            catch (DecoderFallbackException exception)
            {
                problems.Add($"{Path.GetRelativePath(SourceTree.WebProject, path)}: not valid UTF-8 ({exception.Message})");
            }
        }

        problems.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-3/S5")]
    public void StrictDecoder_RejectsAStrayHighByte()
    {
        // The exact defect: a lone 0x82 byte inside a CSS string.
        byte[] broken = [.. "content: \""u8, 0x82, .. "2  \";"u8];

        Should.Throw<DecoderFallbackException>(() => _strict.GetString(broken));
    }
}
