using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>tools/cd/New-FunctionPackage.ps1 (FEAT-023 T7): text pins, and one real run on a temporary directory (no Azure).</summary>
public sealed class NewFunctionPackageTests
{
    private static string Script
    {
        get
        {
            var text = Regex.Replace(RepositoryFiles.Read("tools/cd/New-FunctionPackage.ps1"), @"<#.*?#>", string.Empty, RegexOptions.Singleline);
            return string.Join('\n', text.Split('\n').Where(l => !l.TrimStart().StartsWith('#')));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-1/S1")]
    public void Script_ZipsWithCreateFromDirectory_WritesTheMarkerFirst_AndReadsOnlyTheEnvironment()
    {
        var text = Script;

        text.ShouldContain("CreateFromDirectory");
        text.ShouldNotContain("Compress-Archive");
        text.IndexOf("aianimalfind-build.json", StringComparison.Ordinal).ShouldBeLessThan(text.IndexOf("CreateFromDirectory", StringComparison.Ordinal));
        foreach (var variable in new[] { "PACKAGE_DIR", "OUT_DIR", "BUILD_ID", "COMMIT" })
        {
            text.ShouldContain("$env:" + variable);
        }

        text.ShouldNotContain("az ");
        text.ShouldNotContain("Invoke-WebRequest");
        text.ShouldNotContain("AzCli.ps1");
        Regex.IsMatch(text, @"(?i)password|secret|token|accountkey").ShouldBeFalse();
    }

    private static (int ExitCode, string Stdout, string Dir) Run(Action<string> arrange, string buildId = "321")
    {
        var dir = Path.Combine(Path.GetTempPath(), "aaf-fnpkg-" + Guid.NewGuid().ToString("N"));
        var publish = Path.Combine(dir, "publish");
        Directory.CreateDirectory(publish);
        arrange(publish);
        var script = $"$env:PACKAGE_DIR='{publish}'; $env:OUT_DIR='{Path.Combine(dir, "out")}'; $env:BUILD_ID='{buildId}'; $env:COMMIT='abcdef0123456789'; "
            + "& ./tools/cd/New-FunctionPackage.ps1; exit $LASTEXITCODE";
        var result = PwshRunner.Run(script);
        return (result.ExitCode, result.Stdout, dir);
    }

    private static void FullPublish(string publish)
    {
        File.WriteAllText(Path.Combine(publish, "host.json"), "{\"version\":\"2.0\"}");
        File.WriteAllText(Path.Combine(publish, "AiAnalysis.Functions.dll"), "x");
        Directory.CreateDirectory(Path.Combine(publish, ".azurefunctions"));
        File.WriteAllText(Path.Combine(publish, ".azurefunctions", "Microsoft.Azure.Functions.Worker.Extensions.dll"), "hidden");
        Directory.CreateDirectory(Path.Combine(publish, "sub"));
        File.WriteAllText(Path.Combine(publish, "sub", "a.txt"), "a");
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-1/S1")]
    public void Run_KeepsTheHiddenFolder_PutsTheMarkerAtTheRoot_AndWritesMatchingHashes()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var (exitCode, stdout, dir) = Run(FullPublish);
        try
        {
            exitCode.ShouldBe(0, stdout);
            using (var archive = ZipFile.OpenRead(Path.Combine(dir, "out", "function.zip")))
            {
                var names = archive.Entries.Select(e => e.FullName).ToList();
                names.ShouldContain(".azurefunctions/Microsoft.Azure.Functions.Worker.Extensions.dll");
                names.ShouldContain("host.json");
                names.ShouldContain("aianimalfind-build.json");
                names.ShouldContain("sub/a.txt");
                names.ShouldAllBe(n => !n.Contains((char)92, StringComparison.Ordinal) && !n.StartsWith("publish", StringComparison.Ordinal));

                using var marker = new StreamReader(archive.GetEntry("aianimalfind-build.json")!.Open());
                var json = JsonDocument.Parse(marker.ReadToEnd()).RootElement;
                json.GetProperty("buildId").GetString().ShouldBe("321");
                json.GetProperty("commit").GetString().ShouldBe("abcdef0123456789");
            }

            var bytes = File.ReadAllBytes(Path.Combine(dir, "out", "function.zip"));
            var info = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "out", "function.json"))).RootElement;
            info.GetProperty("sha256").GetString().ShouldBe(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));
#pragma warning disable CA5351 // MD5 is the checksum Azure Blob Storage stores (Content-MD5); it is compared, not used for security.
            info.GetProperty("md5Base64").GetString().ShouldBe(Convert.ToBase64String(System.Security.Cryptography.MD5.HashData(bytes)));
#pragma warning restore CA5351
            info.GetProperty("size").GetInt64().ShouldBe(bytes.Length);
            info.GetProperty("buildId").GetString().ShouldBe("321");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-1/S1")]
    public void Run_FailsWithExitCode2_WhenTheHiddenFolderIsMissing_OrTheBuildIdIsInvalid()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var (noHidden, _, dir1) = Run(publish => File.WriteAllText(Path.Combine(publish, "host.json"), "{}"));
        var (noHost, _, dir2) = Run(publish => File.WriteAllText(Path.Combine(publish, "a.txt"), "a"));
        var (badBuild, _, dir3) = Run(FullPublish, "12;rm");
        try
        {
            noHidden.ShouldBe(2);
            noHost.ShouldBe(2);
            badBuild.ShouldBe(2);
        }
        finally
        {
            foreach (var d in new[] { dir1, dir2, dir3 })
            {
                Directory.Delete(d, recursive: true);
            }
        }
    }
}
