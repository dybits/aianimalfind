namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>
/// Run 48 (first function deploy): the kudu-state blob is served as application/octet-stream, Invoke-WebRequest then returns byte[] and
/// [string] of it is "123 34 ...", so the state was "not JSON". ConvertTo-ResponseText decodes bytes as UTF-8.
/// </summary>
public sealed class ResponseTextTests
{
    [Fact]
    [Trait("AC", "FEAT-023/US-3/S1")]
    public void ConvertToResponseText_DecodesBytesAsUtf8_AndKeepsStrings()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunLibrary(
            "$bytes = [byte[]](@(0xEF, 0xBB, 0xBF) + [Text.Encoding]::UTF8.GetBytes('{\"ActiveDeploymentId\":\"abc\"}')); "
            + "$a = ConvertTo-ResponseText -Content $bytes; "
            + "$b = ConvertTo-ResponseText -Content 'plain'; "
            + "$c = ConvertTo-ResponseText -Content $null; "
            + "$k = ConvertFrom-KuduState -Json $a; "
            + "ConvertTo-Json -Compress @{ a = $a; b = $b; c = $c; active = $k.ActiveDeploymentId }");

        r.ExitCode.ShouldBe(0, r.Stderr);
        using var doc = System.Text.Json.JsonDocument.Parse(r.Stdout);
        doc.RootElement.GetProperty("a").GetString().ShouldBe("{\"ActiveDeploymentId\":\"abc\"}");
        doc.RootElement.GetProperty("b").GetString().ShouldBe("plain");
        doc.RootElement.GetProperty("c").GetString().ShouldBe(string.Empty);
        doc.RootElement.GetProperty("active").GetString().ShouldBe("abc");
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-3/S1")]
    public void BearerRequestBodies_AreDecodedThroughConvertToResponseText()
    {
        var azCli = RepositoryFiles.Read("tools/cd/AzCli.ps1");

        azCli.ShouldNotContain("[string]$response.Content");
        azCli.ShouldContain("ConvertTo-ResponseText -Content $response.Content");
    }
}
