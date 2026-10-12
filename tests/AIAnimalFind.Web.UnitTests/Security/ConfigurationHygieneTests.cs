using System.Text.Json;
using System.Text.RegularExpressions;
using AIAnimalFind.Web.UnitTests.TestSupport;

namespace AIAnimalFind.Web.UnitTests.Security;

/// <summary>
/// Web holds no secret, no Key Vault provider, no Auth project reference and no Google client secret (US-8/S8), and what ships
/// follows the markup rules that the content security policy needs (US-8/S4). These are the automated forms of the greps in the plan.
/// </summary>
public sealed partial class ConfigurationHygieneTests
{
    // Configuration keys the Web settings files may contain (PR A plus the public Google switch and client id of PR B).
    private static readonly string[] _allowedKeyPrefixes =
    [
        "Logging:",
        "AllowedHosts",
        "AuthApi:BaseUrl",
        "AuthApi:Timeout",
        "AuthApi:LogoutTimeout",
        "Session:RefreshBeforeExpiry",
        "Session:RefreshResultCacheDuration",
        "Session:RefreshFailureBackoff",
        "Authentication:Google:Enabled",
        "Authentication:Google:ClientId",
    ];

    private static readonly string[] _forbiddenKeyWords = ["KeyVault", "ConnectionStrings", "Secret", "Password", "Token", "ApiKey", "PrivateKey", "Certificate"];

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(\.[A-Za-z0-9\-]+)+")]
    private static partial Regex EmailAddress();

    private static IEnumerable<string> Keys(JsonElement element, string prefix)
    {
        foreach (var property in element.EnumerateObject())
        {
            var key = prefix.Length == 0 ? property.Name : prefix + ":" + property.Name;
            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var nested in Keys(property.Value, key))
                {
                    yield return nested;
                }
            }
            else
            {
                yield return key;
            }
        }
    }

    private static IEnumerable<(string File, string Key)> SettingsKeys() =>
        Directory.EnumerateFiles(SourceTree.WebProject, "appsettings*.json")
            .SelectMany(file =>
            {
                using var document = JsonDocument.Parse(File.ReadAllText(file));
                return Keys(document.RootElement, string.Empty).Select(key => (Path.GetFileName(file), key)).ToList();
            });

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void SettingsFiles_OnlyContainTheAllowedKeys()
    {
        var keys = SettingsKeys().ToList();

        keys.ShouldNotBeEmpty();
        keys.Where(k => !_allowedKeyPrefixes.Any(prefix => k.Key.StartsWith(prefix, StringComparison.Ordinal))).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void SettingsFiles_HaveNoKeyThatLooksLikeASecretOrAConnection()
    {
        SettingsKeys()
            .Where(k => _forbiddenKeyWords.Any(word => k.Key.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void SettingsFiles_OnlyCarryTheLocalAuthAddressAsAValue()
    {
        var baseUrl = SettingsKeys().Where(k => k.Key == "AuthApi:BaseUrl").ToList();

        baseUrl.Select(k => k.File).ShouldBe(["appsettings.Development.json"]);
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(SourceTree.WebProject, "appsettings.Development.json")));
        document.RootElement.GetProperty("AuthApi").GetProperty("BaseUrl").GetString().ShouldBe("https://localhost:7101/");
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "appsettings.json")).ShouldNotContain("BaseUrl");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void WebAssembly_ReferencesNoAuthProjectNoAzureSdkAndNoKeyVault()
    {
        var referenced = typeof(Program).Assembly.GetReferencedAssemblies().Select(name => name.Name!).ToList();

        referenced.ShouldNotContain(name => name.StartsWith("Auth.", StringComparison.Ordinal));
        referenced.ShouldNotContain(name => name.StartsWith("Azure", StringComparison.OrdinalIgnoreCase));
        referenced.ShouldNotContain(name => name.Contains("KeyVault", StringComparison.OrdinalIgnoreCase));
        referenced.ShouldNotContain(name => name.StartsWith("Microsoft.IdentityModel", StringComparison.Ordinal));
        typeof(Program).Assembly.GetTypes().Select(t => t.Namespace).ShouldNotContain(ns => ns != null && ns.Contains("KeyVault", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void ProjectFile_HasNoPackageOrProjectReference()
    {
        var project = File.ReadAllText(Path.Combine(SourceTree.WebProject, "AIAnimalFind.Web.csproj"));

        project.ShouldNotContain("PackageReference");
        project.ShouldNotContain("ProjectReference");
        project.ShouldNotContain("UserSecretsId");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S1")]
    [Trait("AC", "FEAT-004/US-8/S4")]
    [Trait("AC", "FEAT-004/US-8/S8")]
    [InlineData(@"localStorage|sessionStorage|indexedDB|document\.cookie")]
    [InlineData("MarkupString")]
    [InlineData("ImportMap")]
    [InlineData("@rendermode")]
    [InlineData("blazor\\.web\\.js")]
    [InlineData("KeyVault")]
    [InlineData("ClientSecret")]
    public void ShippedFiles_DoNotContain(string pattern)
    {
        var regex = new Regex(pattern, RegexOptions.CultureInvariant);

        SourceTree.ShippedFiles()
            .Where(file => regex.IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(SourceTree.WebProject, file))
            .ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public void Markup_HasNoInlineStyleNoEventHandlerAttributeAndNoInlineScript()
    {
        var inlineStyle = new Regex("style=\"", RegexOptions.CultureInvariant);
        var handler = new Regex(" on[a-z]+=\"", RegexOptions.CultureInvariant);
        var inlineScript = new Regex(@"<script\s*>|<script(?![^>]*\ssrc=)[^>]*>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        var markup = SourceTree.ShippedFiles().Where(file => file.EndsWith(".razor", StringComparison.Ordinal)).ToList();

        markup.ShouldNotBeEmpty();
        markup.Where(file => inlineStyle.IsMatch(File.ReadAllText(file))).ShouldBeEmpty("inline style");
        markup.Where(file => handler.IsMatch(File.ReadAllText(file))).ShouldBeEmpty("event handler attribute");
        markup.Where(file => inlineScript.IsMatch(File.ReadAllText(file))).ShouldBeEmpty("inline script");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public void AppShell_LoadsOnlyModuleScriptsFromTheJsFolder()
    {
        var app = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "App.razor"));

        var scripts = Regex.Matches(app, "<script[^>]*>", RegexOptions.IgnoreCase).Select(m => m.Value).ToList();
        scripts.ShouldNotBeEmpty();
        scripts.ShouldAllBe(tag => tag.Contains("type=\"module\"", StringComparison.Ordinal) && tag.Contains("src=\"/@Assets[\"js/", StringComparison.Ordinal));
        app.ShouldNotContain("<base", Case.Insensitive);
        Regex.Matches(app, "(href|src)=\"([^\"]*)\"").Select(m => m.Groups[2].Value).Where(v => v.Contains("Assets", StringComparison.Ordinal)).ShouldAllBe(v => v.StartsWith('/'));
        app.ShouldContain("lang=\"en\"");
        app.ShouldNotContain("https://", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S5")]
    public void ShippedFiles_ContainNoRealEmailAddress()
    {
        var offenders = SourceTree.ShippedFiles()
            .SelectMany(file => EmailAddress().Matches(File.ReadAllText(file)).Select(m => (File: Path.GetRelativePath(SourceTree.WebProject, file), m.Value)))
            .Where(hit => !hit.Value.EndsWith("@example.com", StringComparison.OrdinalIgnoreCase) && !hit.Value.EndsWith("@example.org", StringComparison.OrdinalIgnoreCase))
            .ToList();

        offenders.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S1")]
    public void FormsScript_ReadsNoFieldValueAndMakesNoRequest()
    {
        var scripts = SourceTree.ShippedFiles().Where(file => Path.GetFileName(file) == "forms.js").ToList();

        scripts.ShouldNotBeEmpty();
        foreach (var script in scripts)
        {
            var text = File.ReadAllText(script);
            text.ShouldNotContain(".value", customMessage: Path.GetFileName(script));
            text.ShouldNotContain("eval(");
            text.ShouldNotContain("innerHTML");
            text.ShouldNotContain("document.write");
            text.ShouldNotContain("fetch(");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void ShippedFiles_HaveNoTokenShapedOrKeyShapedLiteral()
    {
        var secretShaped = new Regex("\"eyJ|PRIVATE KEY|client_secret|AccountKey=|SharedAccessSignature", RegexOptions.CultureInvariant);

        SourceTree.ShippedFiles()
            .Where(file => secretShaped.IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(SourceTree.WebProject, file))
            .ShouldBeEmpty();
    }
}
