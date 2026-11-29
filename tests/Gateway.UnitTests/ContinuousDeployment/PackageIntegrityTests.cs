using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>SEC-023-04 (SHA-256 release gate) and SEC-023-05 (bounded marker read, size cap).</summary>
public sealed class PackageIntegrityTests
{
    private static readonly string _shaA = new('a', 64);
    private static readonly string _shaB = new('b', 64);

    private static string Script(string name) =>
        string.Join('\n', RepositoryFiles.Read("tools/cd/" + name).Split('\n').Where(l => !l.TrimStart().StartsWith('#')));

    [Fact]
    [Trait("AC", "SEC-023-04")]
    public void Sha256Compare_IsExactLowerCaseHex()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var cases = new (string Actual, string Expected, bool Ok)[]
        {
            (_shaA, _shaA, true),
            (_shaA, _shaB, false),
            (_shaA.ToUpperInvariant(), _shaA.ToUpperInvariant(), false),
            (_shaA, string.Empty, false),
            (string.Empty, _shaA, false),
            ("abc", "abc", false),
            (_shaA[..63], _shaA[..63], false),
        };

        var r = PwshRunner.RunCases("Compare-PackageSha256 -Actual $c.a -Expected $c.e", cases.Select(c => (object)new { a = c.Actual, e = c.Expected }));

        for (var i = 0; i < cases.Length; i++)
        {
            r[i].GetProperty("value").GetBoolean().ShouldBe(cases[i].Ok, $"case {i}");
        }
    }

    [Fact]
    [Trait("AC", "SEC-023-04")]
    public void Deploy_ComparesSha256AtTheReleaseGate_AndRollbackComparesTheRecordedOne()
    {
        var text = Script("Deploy-FunctionApp.ps1");

        // Deploy/Redeploy: the zip against function.json, before any write
        var deploy = text.IndexOf("Compare-PackageSha256 -Actual (Get-Sha256OfFile $zipPath) -Expected $info.sha256", StringComparison.Ordinal);
        deploy.ShouldBeGreaterThan(0);
        deploy.ShouldBeLessThan(text.IndexOf("$state.writeStarted = $true\n$state.result = 'Failed'", StringComparison.Ordinal));

        // the previous package is hashed when captured, the hash is recorded, and Rollback refuses a zip that no longer matches
        text.ShouldContain("$previousSha = Get-Sha256OfFile $previousZip");
        Regex.IsMatch(text, @"function-previous\.json' \(\[ordered\]@\{[^\n]*md5Base64 = \$previousMd5; sha256 = \$previousSha;").ShouldBeTrue();
        var rollback = text.IndexOf("Compare-PackageSha256 -Actual (Get-Sha256OfFile $previousZip) -Expected $expectedSha", StringComparison.Ordinal);
        rollback.ShouldBeGreaterThan(0);
        rollback.ShouldBeLessThan(text.IndexOf("Send-Package $previousZip", StringComparison.Ordinal));
        // MD5 is kept only for the Content-MD5 comparison with the blob and as a second check
        text.ShouldContain("Compare-PackageMd5");
    }

    [Fact]
    [Trait("AC", "SEC-023-05")]
    public void BoundedRead_ReturnsTextUpToTheCap_AndNullForMore()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var cases = new object[]
        {
            new { n = 10, max = 64 },
            new { n = 64, max = 64 },
            new { n = 65, max = 64 },
            new { n = 100000, max = 65536 },
            new { n = 0, max = 64 },
        };
        var r = PwshRunner.RunCases(
            "$bytes = [byte[]]::new($c.n); [Array]::Fill($bytes, [byte]97); $ms = [System.IO.MemoryStream]::new($bytes); $t = Read-BoundedText -Stream $ms -MaxChars $c.max; if ($null -eq $t) { -1 } else { $t.Length }",
            cases);

        r.Select(x => x.GetProperty("value").GetInt32()).ShouldBe([10, 64, -1, -1, 0]);
    }

    [Theory]
    [InlineData("38000000", true)]
    [InlineData("314572800", true)]
    [InlineData("314572801", false)]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("", false)]
    [InlineData("abc", false)]
    [Trait("AC", "SEC-023-05")]
    public void PackageSize_MustBeKnownPositiveAndAtMost300Mb(string length, bool expected)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases("Test-PackageSizeAllowed -Length $c", [length]);

        r[0].GetProperty("value").GetBoolean().ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "SEC-023-05")]
    public void Script_DownloadsPackagesOnlyThroughTheSizeCheckedHelper_AndReadsTheMarkerBounded()
    {
        var text = Script("Deploy-FunctionApp.ps1");

        // no package (.zip blob) is fetched with a plain Get-Blob: only through Get-PackageBlob (HEAD, size check, download, size check)
        Regex.IsMatch(text, @"Get-Blob\s+""[^""]*\.zip""\s+\$").ShouldBeFalse();
        text.ShouldContain("Get-PackageBlob \"$activeId.zip\" $previousZip");
        text.ShouldContain("Get-PackageBlob \"$($kudu.ActiveDeploymentId).zip\" $temp");
        var helper = text[text.IndexOf("function Get-PackageBlob", StringComparison.Ordinal)..];
        helper.IndexOf("Test-PackageSizeAllowed -Length $head.ContentLength", StringComparison.Ordinal).ShouldBeLessThan(helper.IndexOf("$download = Get-Blob $Name $OutFile", StringComparison.Ordinal));
        helper.ShouldContain("-Length (Get-Item -LiteralPath $OutFile).Length");
        text.ShouldContain("Read-BoundedText -Stream $entry.Open() -MaxChars 65536");
        text.ShouldNotContain("ReadToEnd");
    }
}
