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
        "MainApi:BaseUrl",
        "MainApi:Timeout",
        "MainApi:UploadTimeout",
        "Session:RefreshBeforeExpiry",
        "Session:RefreshResultCacheDuration",
        "Session:RefreshFailureBackoff",
        "AccountRemoval:PeriodDays",
        "Authentication:Google:Enabled",
        "Authentication:Google:ClientId",
        "Map:Enabled",
        "Map:TileUrlTemplate",
        "Map:DefaultCenter:Latitude",
        "Map:DefaultCenter:Longitude",
        "Map:DefaultZoom",
        "Geocoding:",
    ];

    /// <summary>The project owner's public contact, committed on purpose as <c>Geocoding:Contact</c> (human decision, FEAT-008 Gate 2): the Nominatim policy wants an identifying contact in the User-Agent.</summary>
    private const string ProjectContactEmail = "20220547@student.ehu.lt";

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
        // Web reaches Auth and Main through the API gateway: both addresses are the local gateway, never a service directly.
        document.RootElement.GetProperty("AuthApi").GetProperty("BaseUrl").GetString().ShouldBe("https://localhost:7401/");
        document.RootElement.GetProperty("MainApi").GetProperty("BaseUrl").GetString().ShouldBe("https://localhost:7401/");
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "appsettings.json")).ShouldNotContain("BaseUrl");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void WebAssembly_ReferencesNoAuthProjectNoAzureSdkAndNoKeyVault()
    {
        var referenced = typeof(Program).Assembly.GetReferencedAssemblies().Select(name => name.Name!).ToList();

        referenced.ShouldNotContain(name => name.StartsWith("Auth.", StringComparison.Ordinal));
        // FEAT-018 (ADR-0028): Web may use Azure.Identity and the Data Protection packages (Blob ring wrapped by a Key Vault key); no other Azure SDK.
        referenced.Where(name => name.StartsWith("Azure", StringComparison.OrdinalIgnoreCase)).ShouldBeSubsetOf(["Azure.Core", "Azure.Identity", "Azure.Storage.Blobs", "Azure.Storage.Common", "Azure.Extensions.AspNetCore.DataProtection.Blobs", "Azure.Extensions.AspNetCore.DataProtection.Keys", "Azure.Security.KeyVault.Keys"]);
        referenced.ShouldNotContain(name => name.Contains("KeyVault.Secrets", StringComparison.OrdinalIgnoreCase));
        referenced.ShouldNotContain(name => name.StartsWith("Microsoft.IdentityModel", StringComparison.Ordinal));
        typeof(Program).Assembly.GetTypes().Select(t => t.Namespace).ShouldNotContain(ns => ns != null && ns.Contains("KeyVault", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void ProjectFile_HasNoPackageReferenceAndOnlyTheObservabilityProjectReference()
    {
        var project = File.ReadAllText(Path.Combine(SourceTree.WebProject, "AIAnimalFind.Web.csproj"));

        // FEAT-018 (ADR-0028): exactly the three packages of the Data Protection ring, versions in Directory.Packages.props.
        System.Text.RegularExpressions.Regex.Matches(project, "<PackageReference Include=\"([^\"]+)\"").Select(m => m.Groups[1].Value)
            .ShouldBe(["Azure.Identity", "Azure.Extensions.AspNetCore.DataProtection.Blobs", "Azure.Extensions.AspNetCore.DataProtection.Keys"]);

        // The one project Web may reference is the tracing set-up shared by every process: no service code, no Azure SDK, no secret.
        var references = System.Text.RegularExpressions.Regex.Matches(project, "<ProjectReference Include=\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value)
            .ToList();
        references.ShouldBe([@"..\..\BuildingBlocks\Observability\AIAnimalFind.Observability.csproj"]);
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
    [InlineData(@"SecretClient|Azure.Security.KeyVault.Secrets|AddAzureKeyVault")]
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

        // Exactly one other script is allowed: the vendored Leaflet (ADR-0019), a deferred classic script from this site's lib folder,
        // loaded on the map pages only. Every other script is a module from the js folder.
        const string leaflet = "<script defer src=\"/@Assets[\"lib/leaflet/leaflet.js\"]\">";
        scripts.Where(tag => tag == leaflet).Count().ShouldBe(1);
        scripts.Where(tag => tag != leaflet)
            .ShouldAllBe(tag => tag.Contains("type=\"module\"", StringComparison.Ordinal) && tag.Contains("src=\"/@Assets[\"js/", StringComparison.Ordinal));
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
            .Where(hit => !(hit.File == "appsettings.Development.json" && hit.Value == ProjectContactEmail))
            // FEAT-015 (Q1): the operator published this one address on the privacy page, on purpose. No other file, no other address.
            .Where(hit => !(hit.File == Path.Combine("Components", "Pages", "Privacy.razor") && hit.Value == ProjectContactEmail))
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

    private static string GoogleScript() => File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "js", "google-signin.js"));

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S6")]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public void GoogleScript_KeepsTheVerifierInOneVariableAndOffEveryChannel()
    {
        var text = GoogleScript();

        // A new 32-byte verifier per attempt, hashed with WebCrypto; dropped after use; the closure variable is the only holder.
        text.ShouldContain("crypto.getRandomValues(raw)");
        text.ShouldContain("new Uint8Array(32)");
        text.ShouldContain("crypto.subtle.digest('SHA-256'");
        text.ShouldContain("verifier = null");
        text.ShouldContain("let verifier = null;");
        text.ShouldContain("auto_select: false");

        foreach (var line in text.ReplaceLineEndings("\n").Split('\n').Where(l => l.Contains("verifier", StringComparison.OrdinalIgnoreCase) && !l.TrimStart().StartsWith("//", StringComparison.Ordinal)))
        {
            string[] channels = ["dataset", "setAttribute", "console", "textContent", "location", "href", "Storage", "cookie", "document.", "history", "URLSearchParams"];
            channels.Where(channel => line.Contains(channel, StringComparison.Ordinal)).ShouldBeEmpty($"verifier on a forbidden channel: {line.Trim()}");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public void GoogleScript_UsesAnExplicitClickOnlyAndNoDynamicCodeOrStorage()
    {
        var text = GoogleScript();

        text.ShouldNotContain(".prompt(");
        text.ShouldNotContain("prompt(");
        text.ShouldNotContain("eval(");
        text.ShouldNotContain("new Function");
        text.ShouldNotContain("innerHTML");
        text.ShouldNotContain("document.write");
        text.ShouldNotContain("console.");
        text.ShouldNotContain("XMLHttpRequest");
        text.ShouldNotContain("localStorage");
        text.ShouldNotContain("sessionStorage");
        text.ShouldNotContain("indexedDB");
        text.ShouldNotContain("document.cookie");
        text.ShouldContain("renderButton(");
        text.ShouldContain("locale: 'en'");
        text.ShouldContain("credentials: 'same-origin'");
        text.ShouldContain("'X-CSRF-TOKEN'");
        text.ShouldContain("window.location.assign(");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public void GoogleScript_LoadsGoogleFromTheOneAllowedAddressAndTalksOnlyToThisSite()
    {
        var addresses = Regex.Matches(GoogleScript(), @"https?://[^\s'""`)]+").Select(m => m.Value).ToList();

        addresses.ShouldBe(["https://accounts.google.com/gsi/client"]);
        GoogleScript().ShouldContain("script.onerror = showUnavailable;");
        GoogleScript().ShouldContain("script.onload = ");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S4")]
    [Trait("AC", "FEAT-004/BR-10")]
    public void GoogleScript_IsReferencedByTheButtonComponentOnly_AndTheButtonOnlyByLoginAndRegister()
    {
        var markup = SourceTree.ShippedFiles().Where(file => file.EndsWith(".razor", StringComparison.Ordinal)).ToDictionary(file => Path.GetRelativePath(SourceTree.WebProject, file), File.ReadAllText);

        markup.Where(entry => entry.Value.Contains("google-signin.js", StringComparison.Ordinal)).Select(entry => entry.Key)
            .ShouldBe([Path.Combine("Components", "Account", "GoogleSignInButton.razor")]);
        markup.Where(entry => entry.Value.Contains("<GoogleSignInButton", StringComparison.Ordinal)).Select(entry => entry.Key).OrderBy(key => key, StringComparer.Ordinal)
            .ShouldBe([Path.Combine("Components", "Pages", "Login.razor"), Path.Combine("Components", "Pages", "Register.razor")]);
        markup.Where(entry => entry.Value.Contains("accounts.google.com", StringComparison.OrdinalIgnoreCase)).ShouldBeEmpty("Google addresses live in the script and the CSP only");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S1")]
    public void FormsScript_IsStillTheOnlyScriptOfTheAppShell()
    {
        var app = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "App.razor"));

        app.ShouldNotContain("google", Case.Insensitive);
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
