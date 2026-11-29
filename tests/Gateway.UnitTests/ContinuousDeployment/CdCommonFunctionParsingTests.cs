namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>Names, host allow-list, parsers and package identity for the function deploy (FEAT-023 T3, T7), run through pwsh.</summary>
public sealed class CdCommonFunctionParsingTests
{
    private const string Md5A = "1B2M2Y8AsgTpgAmY7PhCfg==";
    private const string Md5B = "ICy5YqxZB1uWSwcVLSNLcA==";

    private static readonly object[] _kuduNameCases =
    [
        new[] { "0124b8ea-1111.zip", "kudu-state-abc123.json" },
        new[] { "kudu-state-a.json", "kudu-state-b.json" },
        new[] { "0124b8ea-1111.zip" },
        Array.Empty<string>(),
        new[] { "../kudu-state-a.json" },
    ];

    [Fact]
    [Trait("AC", "FEAT-023/US-1/S1")]
    public void GetCdNames_DerivesTheFunctionNames_AndTheyMatchTheMainBicepTemplates()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases("$n = Get-CdNames -NameSuffix $c; @{ f = $n.FunctionApp; s = $n.HostStorage; c = $n.DeploymentContainer; t = $n.SystemTopic; e = $n.EventSubscription }", ["dev-sdc2"]);

        var v = r[0].GetProperty("value");
        v.GetProperty("f").GetString().ShouldBe("func-aianimalfind-dev-sdc2");
        v.GetProperty("s").GetString().ShouldBe("stfnaianimalfinddevsdc2");
        v.GetProperty("c").GetString().ShouldBe("deploymentpackage");
        v.GetProperty("t").GetString().ShouldBe("evgt-aianimalfind-st-dev-sdc2");
        v.GetProperty("e").GetString().ShouldBe("evgs-aianimalfind-listingstate-dev-sdc2");

        var bicep = RepositoryFiles.Read("infra/main.bicep");
        foreach (var template in new[] { "'func-aianimalfind-${env}-${suffix}'", "'stfnaianimalfind${env}${suffix}'", "'evgt-aianimalfind-st-${env}-${suffix}'", "'evgs-aianimalfind-listingstate-${env}-${suffix}'" })
        {
            bicep.ShouldContain(template);
        }
    }

    [Theory]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/publish?RemoteBuild=false&Deployer=aianimalfind-cd", "POST", true)]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/publish?RemoteBuild=false&Deployer=aianimalfind-cd", "GET", false)]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/publish?RemoteBuild=false&Deployer=aianimalfind-cd", "HEAD", false)]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/publish", "POST", false)]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/publish?RemoteBuild=true&Deployer=aianimalfind-cd", "POST", false)]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/publish?RemoteBuild=false&Deployer=aianimalfind-cd&x=1", "POST", false)]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/publish?RemoteBuild=false&RemoteBuild=false", "POST", false)]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/publish?RemoteBuild=false&Deployer=other", "POST", false)]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/deployments", "GET", false)]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/deployments", "POST", false)]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/zipdeploy", "POST", false)]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/vfs/site/wwwroot/host.json", "GET", false)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage?restype=container&comp=list&prefix=", "GET", true)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage?restype=container&comp=list&prefix=", "HEAD", false)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage?restype=container&comp=list&prefix=", "POST", false)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage/kudu-state-abc.json", "GET", true)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage/0124b8ea-aaaa.zip", "HEAD", true)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage/0124b8ea-aaaa.zip", "POST", false)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage/0124b8ea-aaaa.zip?comp=metadata", "GET", false)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage?restype=container&comp=list&prefix=a/b", "GET", false)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage?restype=container", "GET", false)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage?restype=container&comp=acl&prefix=", "GET", false)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage", "GET", false)]
    [InlineData("https://func-other-dev-sdc2.scm.azurewebsites.net/api/publish?RemoteBuild=false&Deployer=aianimalfind-cd", "POST", false)]
    [InlineData("http://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/publish?RemoteBuild=false&Deployer=aianimalfind-cd", "POST", false)]
    [InlineData("https://user@func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/publish?RemoteBuild=false&Deployer=aianimalfind-cd", "POST", false)]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net:8443/api/publish?RemoteBuild=false&Deployer=aianimalfind-cd", "POST", false)]
    [InlineData("https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api/../publish?RemoteBuild=false&Deployer=aianimalfind-cd", "POST", false)]
    [InlineData("https://func-aianimalfind-dev-sdc2.azurewebsites.net/api/publish?RemoteBuild=false&Deployer=aianimalfind-cd", "POST", false)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/azure-webjobs-secrets/host.json", "GET", false)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackagex/a.zip", "GET", false)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage/../azure-webjobs-secrets/x", "GET", false)]
    [InlineData("https://stdlaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage/a.zip", "GET", false)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage/a.zip?sv=2022&sig=abc", "GET", false)]
    [InlineData("https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage#x", "GET", false)]
    [InlineData(@"https://func-aianimalfind-dev-sdc2.scm.azurewebsites.net/api\publish?RemoteBuild=false&Deployer=aianimalfind-cd", "POST", false)]
    [InlineData(@"https://stfnaianimalfinddevsdc2.blob.core.windows.net/deploymentpackage/..\azure-webjobs-secrets\x", "GET", false)]
    [InlineData("", "GET", false)]
    [InlineData("not a url", "GET", false)]
    [Trait("AC", "SEC-023-03")]
    public void TestAllowedHost_IsMethodAware_PostOnlyToPublish_GetHeadOnlyToTheContainer(string uri, string method, bool expected)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases("Test-AllowedHost -Uri $c.u -NameSuffix 'dev-sdc2' -Method $c.m", [new { u = uri, m = method }]);

        r[0].GetProperty("value").GetBoolean().ShouldBe(expected, $"{method} {uri}");
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-3/S1")]
    public void TestScmHost_PicksTheRepositoryHost_AndRejectsForeignOrAmbiguousHosts()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        const string site = "func-aianimalfind-dev-sdc2";
        var cases = new object[]
        {
            new[] { new { name = $"{site}.azurewebsites.net", hostType = "Standard" }, new { name = $"{site}.scm.azurewebsites.net", hostType = "Repository" } },
            new[] { new { name = $"{site}.azurewebsites.net", hostType = "Standard" } },
            new[] { new { name = "evil.scm.azurewebsites.net", hostType = "Repository" } },
            new[] { new { name = $"{site}.scm.azurewebsites.net.evil.example", hostType = "Repository" } },
            new[] { new { name = $"{site}.scm.azurewebsites.net", hostType = "Repository" }, new { name = $"{site}.scm.azurewebsites.net", hostType = "Repository" } },
            Array.Empty<object>(),
        };

        var r = PwshRunner.RunCases($"Test-ScmHost -HostNameSslStates $c -SiteName '{site}'", cases);

        r[0].GetProperty("value").GetString().ShouldBe($"{site}.scm.azurewebsites.net");
        r.Skip(1).ShouldAllBe(x => !x.GetProperty("ok").GetBoolean());
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-3/S3")]
    public void KuduState_NeedsExactlyOneStateBlob_ReadsTheThreeFieldsTolerantly_AndRejectsGarbage()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var names = PwshRunner.RunCases("Get-KuduStateBlobName -BlobNames @($c)", _kuduNameCases);
        names[0].GetProperty("value").GetString().ShouldBe("kudu-state-abc123.json");
        names.Skip(1).ShouldAllBe(x => !x.GetProperty("ok").GetBoolean());

        var states = PwshRunner.RunCases("ConvertFrom-KuduState -Json $c", new object[]
        {
            "{\"ActiveDeploymentId\":\"0124b8ea-aaaa\",\"LatestDeploymentId\":\"0124b8ea-bbbb\",\"Status\":\"Success\",\"Extra\":{\"x\":1}}",
            "{\"activedeploymentid\":\"0124b8ea-aaaa\"}",
            "﻿{\"ActiveDeploymentId\":\"0124b8ea-aaaa\"}",
            "{}",
            "",
            "not json",
            "[1,2]",
            "{\"ActiveDeploymentId\":\"x y;z\"}",
        });
        var first = states[0].GetProperty("value");
        first.GetProperty("ActiveDeploymentId").GetString().ShouldBe("0124b8ea-aaaa");
        first.GetProperty("LatestDeploymentId").GetString().ShouldBe("0124b8ea-bbbb");
        first.GetProperty("Status").GetString().ShouldBe("Success");
        states[1].GetProperty("value").GetProperty("ActiveDeploymentId").GetString().ShouldBe("0124b8ea-aaaa");
        states[1].GetProperty("value").GetProperty("Status").GetString().ShouldBe(string.Empty);
        states[2].GetProperty("value").GetProperty("ActiveDeploymentId").GetString().ShouldBe("0124b8ea-aaaa");
        states[3].GetProperty("value").GetProperty("ActiveDeploymentId").GetString().ShouldBe(string.Empty);
        states.Skip(4).ShouldAllBe(x => !x.GetProperty("ok").GetBoolean());
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-3/S3")]
    public void BlobListXml_YieldsTheNames_AndRefusesDtdsAndGarbage()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        const string xml = "﻿<?xml version=\"1.0\" encoding=\"utf-8\"?><EnumerationResults><Blobs><Blob><Name>a.zip</Name></Blob><Blob><Name>kudu-state-x.json</Name></Blob></Blobs></EnumerationResults>";
        var r = PwshRunner.RunCases("ConvertFrom-BlobListXml -Xml $c", new object[]
        {
            xml,
            "<EnumerationResults><Blobs /></EnumerationResults>",
            "<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///etc/passwd\">]><EnumerationResults><Blobs><Blob><Name>&e;</Name></Blob></Blobs></EnumerationResults>",
            "<broken",
        });

        r[0].GetProperty("value").EnumerateArray().Select(e => e.GetString()).ShouldBe(["a.zip", "kudu-state-x.json"]);
        r[1].GetProperty("value").GetArrayLength().ShouldBe(0);
        r[2].GetProperty("ok").GetBoolean().ShouldBeFalse();
        r[3].GetProperty("ok").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-023/US-4/S1")]
    public void PackageIdentity_ReadsTheMarker_AndFallsBackToTheManualBaseline()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases("Get-PackageIdentity -MarkerText $c", new object[]
        {
            "{\"buildId\":\"456\",\"commit\":\"abcdef1\",\"createdUtc\":\"2026-11-29T10:00:00Z\"}",
            "﻿{\"buildId\":\"456\"}",
            "{\"buildId\":456}",
            "",
            "{}",
            "{\"buildId\":\"abc\"}",
            "{\"buildId\":\"1;rm\"}",
            "not json",
            "[1]",
        });

        r.Select(x => x.GetProperty("value").GetString()).ShouldBe(["456", "456", "456", "manual-baseline", "manual-baseline", "manual-baseline", "manual-baseline", "manual-baseline", "manual-baseline"]);
    }

    [Theory]
    [InlineData(Md5A, Md5A, true)]
    [InlineData(Md5A, Md5B, false)]
    [InlineData("1b2m2y8asgtpgamy7phcfg==", Md5A, false)] // case-sensitive
    [InlineData("", Md5A, false)]
    [InlineData(Md5A, "", false)]
    [InlineData("not-base64", "not-base64", false)]
    [Trait("AC", "FEAT-023/US-3/S1")]
    public void ComparePackageMd5_IsExactAndCaseSensitive(string actual, string expected, bool match)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases("Compare-PackageMd5 -Actual $c.a -Expected $c.e", [new { a = actual, e = expected }]);

        r[0].GetProperty("value").GetBoolean().ShouldBe(match);
    }

    [Theory]
    [InlineData(500, "", true)]
    [InlineData(503, "", true)]
    [InlineData(429, "", true)]
    [InlineData(409, "Deployment in progress", true)]
    [InlineData(409, "conflict", false)]
    [InlineData(400, "", false)]
    [InlineData(401, "", false)]
    [InlineData(403, "", false)]
    [InlineData(404, "", false)]
    [InlineData(200, "", false)]
    [Trait("AC", "FEAT-023/NFR-6")]
    public void PublishRetryable_RetriesOnlyTransientAnswers(int status, string body, bool expected)
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var r = PwshRunner.RunCases("Test-FunctionPublishRetryable -StatusCode $c.s -Body $c.b", [new { s = status, b = body }]);

        r[0].GetProperty("value").GetBoolean().ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-023/BR-5")]
    public void BuildMarkerAndPackageInfo_ValidateTheirInputs()
    {
        Assert.SkipUnless(PwshRunner.Available, PwshRunner.SkipReason);

        var markers = PwshRunner.RunCases("$t = if ($c.t -is [datetime]) { $c.t.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') } else { $c.t }; New-BuildMarker -BuildId $c.b -Commit $c.c -CreatedUtc $t", new object[]
        {
            new { b = "456", c = "abcdef0123", t = "2026-11-29T10:00:00Z" },
            new { b = "45a", c = "abcdef0123", t = "2026-11-29T10:00:00Z" },
            new { b = "456", c = "XYZ", t = "2026-11-29T10:00:00Z" },
            new { b = "456", c = "abcdef0123", t = "yesterday" },
            new { b = "456", c = "abcdef0123;rm", t = "2026-11-29T10:00:00Z" },
        });
        var marker = markers[0].GetProperty("value").GetString()!;
        System.Text.Json.JsonDocument.Parse(marker).RootElement.GetProperty("buildId").GetString().ShouldBe("456");
        markers.Skip(1).ShouldAllBe(x => !x.GetProperty("ok").GetBoolean());

        var sha = new string('a', 64);
        var infos = PwshRunner.RunCases("New-PackageInfo -BuildId $c.b -Commit $c.c -Sha256 $c.s -Md5Base64 $c.m -Size ([long]$c.z)", new object[]
        {
            new { b = "456", c = "abcdef0123", s = sha, m = Md5A, z = 38000000 },
            new { b = "x", c = "abcdef0123", s = sha, m = Md5A, z = 1 },
            new { b = "456", c = "zz", s = sha, m = Md5A, z = 1 },
            new { b = "456", c = "abcdef0123", s = "ABC", m = Md5A, z = 1 },
            new { b = "456", c = "abcdef0123", s = sha, m = "nope", z = 1 },
            new { b = "456", c = "abcdef0123", s = sha, m = Md5A, z = 0 },
        });
        var info = infos[0].GetProperty("value");
        info.GetProperty("md5Base64").GetString().ShouldBe(Md5A);
        info.GetProperty("size").GetInt64().ShouldBe(38000000);
        infos.Skip(1).ShouldAllBe(x => !x.GetProperty("ok").GetBoolean());
    }
}
