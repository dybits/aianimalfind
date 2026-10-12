using System.Globalization;
using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>QA edge cases for BR-8 that the developer matrix does not list: hidden characters, locale, real user paths, and an invariant over random hostile input.</summary>
public sealed class ReturnUrlPolicyEdgeCaseTests
{
    [Theory]
    [Trait("AC", "FEAT-004/US-2/S6")]
    [Trait("AC", "FEAT-004/BR-8")]
    [InlineData("/%09/evil.example")]
    [InlineData("/%0d%0aLocation:%20https://evil.example")]
    [InlineData("/%C2%A0x")]
    [InlineData("/%E2%80%A8x")]
    [InlineData("/%E2%80%A9x")]
    [InlineData("/a b")]
    [InlineData("/\u0085x")]
    [InlineData("/%2F%5Cevil.example")]
    [InlineData("/%5C%2Fevil.example")]
    [InlineData("/%2f%2F")]
    public void Resolve_HiddenWhitespaceControlOrEncodedSeparators_BecomesTheDefault(string candidate)
    {
        ReturnUrlPolicy.IsAllowed(candidate).ShouldBeFalse();
        ReturnUrlPolicy.Resolve(candidate).ShouldBe("/account");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S1")]
    [Trait("AC", "FEAT-004/BR-8")]
    [InlineData("/account?next=//evil.example")]
    [InlineData("/account?next=https://evil.example")]
    [InlineData("/account#//evil.example")]
    [InlineData("/admin/users?page=2&q=%D0%B0")]
    [InlineData("/%D0%BF%D1%80%D0%B8%D0%B2%D0%B5%D1%82")]
    [InlineData("/Übersicht/ä")]
    [InlineData("/ACCOUNT")]
    public void Resolve_QueryOrFragmentThatLooksLikeAUrl_AndUnicodePaths_AreKeptBecauseTheyOnlyChooseAnInAppPage(string candidate)
    {
        ReturnUrlPolicy.Resolve(candidate).ShouldBe(candidate);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S1")]
    [Trait("AC", "FEAT-004/BR-8")]
    [InlineData("tr-TR")]
    [InlineData("az-Latn-AZ")]
    [InlineData("ar-SA")]
    [InlineData("th-TH")]
    public void Resolve_DeniedPathsInTheirUpperCaseForm_AreDeniedWhateverTheServerCulture(string culture)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);

            // "I" lower-cases to a dotless i in Turkish; the comparison has to stay ordinal.
            foreach (var path in new[] { "/LOGIN", "/REGISTER", "/ERROR", "/ACCOUNT/LOGOUT", "/ACCOUNT/GOOGLE", "/Login", "/rEgIsTeR" })
            {
                ReturnUrlPolicy.Resolve(path).ShouldBe("/account", path);
            }

            ReturnUrlPolicy.Resolve("/LOGINX").ShouldBe("/LOGINX");
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S6")]
    [Trait("AC", "FEAT-004/BR-8")]
    public void Resolve_RandomHostileInput_NeverLeavesTheApp()
    {
        // Seeded, so a failure is reproducible. The oracle is independent of the policy: resolve the result (as is, and
        // percent-decoded once the way a lenient client might) against the app origin and require the same origin.
        var app = new Uri("https://app.test:7201/");
        string[] alphabet = ["/", "/", "\\", "%2F", "%2f", "%5C", "%5c", "%09", "%0A", "%00", ".", "..", ":", "@", "?", "#", " ", "\t", "a", "login", "evil.example", "http", "https:", "javascript:", "//", " ", "%C2%A0"];
        var random = new Random(20261012);

        for (var round = 0; round < 5000; round++)
        {
            var parts = Enumerable.Range(0, random.Next(1, 8)).Select(_ => alphabet[random.Next(alphabet.Length)]);
            var candidate = string.Concat(parts);

            var result = ReturnUrlPolicy.Resolve(candidate);

            result.ShouldStartWith("/", Case.Sensitive, candidate);
            result.ShouldNotStartWith("//", Case.Sensitive, candidate);
            result.ShouldNotStartWith("/\\", Case.Sensitive, candidate);
            StaysOnTheApp(app, result).ShouldBeTrue($"'{result}' from '{candidate}'");
            StaysOnTheApp(app, Uri.UnescapeDataString(result)).ShouldBeTrue($"decoded '{result}' from '{candidate}'");
            ReturnUrlPolicy.DeniedPaths.Contains(PathOnly(result)).ShouldBeFalse($"'{result}' from '{candidate}'");
        }
    }

    private static bool StaysOnTheApp(Uri app, string value) =>
        Uri.TryCreate(app, value, out var resolved) && resolved.Scheme == app.Scheme && resolved.Authority == app.Authority;

    private static string PathOnly(string value)
    {
        var end = value.IndexOfAny(['?', '#']);
        var path = end < 0 ? value : value[..end];
        return path.Length > 1 ? path.TrimEnd('/') : path;
    }
}
