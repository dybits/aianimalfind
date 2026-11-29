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
}
