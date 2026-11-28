using System.Text.RegularExpressions;

namespace Gateway.UnitTests.ContinuousDeployment;

/// <summary>Bicep structure of the telemetry rights and the connection-string setting (FEAT-021, INFRA-014). Text checks only.</summary>
public sealed class AppInsightsPublisherBicepTests
{
    private const string PublisherRoleId = "3913510d-42f4-4e42-8a64-420c390055eb";

    [Fact]
    [Trait("AC", "FEAT-021/US-9/S1")]
    public void Marker_IsTheCurrentChangeRequest()
    {
        RepositoryFiles.Read("infra/change-request.txt").Trim().ShouldBe("INFRA-015");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-3/S1")]
    public void AppInsightsTables_And_Component_Keep30Days()
    {
        RepositoryFiles.Read("infra/modules/appInsights.bicep").ShouldContain("RetentionInDays: 30");

        var retention = RepositoryFiles.Read("infra/modules/appInsightsTableRetention.bicep");
        foreach (var table in new[] { "AppRequests", "AppDependencies", "AppTraces", "AppExceptions", "AppMetrics", "AppEvents" })
        {
            retention.ShouldContain($"'{table}'");
        }

        retention.ShouldContain("retentionInDays: retentionInDays");
        retention.ShouldContain("totalRetentionInDays: retentionInDays");
        Regex.IsMatch(retention, @"param retentionInDays int = 30").ShouldBeTrue();
        RepositoryFiles.Read("infra/main.bicep").ShouldContain("module appInsightsTableRetention 'modules/appInsightsTableRetention.bicep'");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-3/S1")]
    public void Statsbeat_IsDisabledOnTheFourApps_WithTheNameTheExporterReads()
    {
        var main = RepositoryFiles.Read("infra/main.bicep");
        var commonStart = main.IndexOf("var commonEnv = concat(", StringComparison.Ordinal);
        var commonEnd = main.IndexOf("var googleEnabled", StringComparison.Ordinal);
        main[commonStart..commonEnd].ShouldContain("{ name: 'APPLICATIONINSIGHTS_STATSBEAT_DISABLED', value: 'true' }");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-9/S1")]
    public void Pipeline_PinsTheContainerAppExtension()
    {
        Regex.IsMatch(RepositoryFiles.Read("azure-pipelines.yml"), @"(?m)^  CONTAINERAPP_EXTENSION_VERSION: '[0-9]+\.[0-9]+\.[0-9]+(b[0-9]+)?'\r?$").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S3")]
    public void MainBicep_SetsTheConnectionStringEnvOnCommonEnv_FromTheModuleOutput()
    {
        var main = RepositoryFiles.Read("infra/main.bicep");

        Regex.Count(main, "APPLICATIONINSIGHTS_CONNECTION_STRING").ShouldBe(1);
        var commonStart = main.IndexOf("var commonEnv = concat(", StringComparison.Ordinal);
        var commonEnd = main.IndexOf("var googleEnabled", StringComparison.Ordinal);
        commonStart.ShouldBeGreaterThan(0);
        var common = main[commonStart..commonEnd];
        Regex.IsMatch(common, @"name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: aiAppInsights\.outputs\.connectionString \}").ShouldBeTrue();

        foreach (var env in new[] { "authEnv", "mainEnv", "gatewayEnv", "webEnv" })
        {
            Regex.IsMatch(main, @"var " + env + @" = concat\(\s+commonEnv,").ShouldBeTrue(env);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S1")]
    public void MainBicep_AssignsThePublisherRoleToTheFourAppIdentities()
    {
        var main = RepositoryFiles.Read("infra/main.bicep");
        var start = main.IndexOf("module appInsightsPublishers ", StringComparison.Ordinal);
        start.ShouldBeGreaterThan(0);
        var end = main.IndexOf("\r\n}", start, StringComparison.Ordinal);
        if (end < 0)
        {
            end = main.IndexOf("\n}", start, StringComparison.Ordinal);
        }

        var module = main[start..end];

        module.ShouldContain("modules/appInsightsPublisherAssignments.bicep");
        module.ShouldContain("scope: rg");
        Regex.Count(module, @"principalId: \w+\.outputs\.principalId").ShouldBe(4);
        foreach (var app in new[] { "authApp", "mainApp", "gatewayApp", "webApp" })
        {
            module.ShouldContain($"principalId: {app}.outputs.principalId, principalResourceId: {app}Id");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S1")]
    public void PublisherModule_UsesMonitoringMetricsPublisherAtTheAppInsightsScope()
    {
        var text = RepositoryFiles.Read("infra/modules/appInsightsPublisherAssignments.bicep");

        text.ShouldContain($"var monitoringMetricsPublisherRoleId = '{PublisherRoleId}'");
        Regex.Count(text, @"(?m)^\s+scope: appi\r?$").ShouldBe(1);
        text.ShouldContain("guid(appi.id, p.principalResourceId, monitoringMetricsPublisherRoleId)");
        Regex.Count(text, @"principalType: 'ServicePrincipal'").ShouldBe(1);
        text.ShouldNotContain("roleAssignments/write");
        text.ShouldNotContain("scope: subscription");
        text.ShouldNotContain("resourceGroup()");
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S4")]
    public void Infra_HasNoInstrumentationKeyLiteral()
    {
        foreach (var file in RepositoryFiles.Files("infra", "*").Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            var text = File.ReadAllText(file);
            Regex.IsMatch(text, "InstrumentationKey=[0-9a-fA-F]{8}-", RegexOptions.IgnoreCase).ShouldBeFalse(file);
            text.ShouldNotContain("IngestionEndpoint=", Case.Insensitive, file);
        }

        RepositoryFiles.Read("azure-pipelines.yml").ShouldNotContain("APPLICATIONINSIGHTS_CONNECTION_STRING");
        foreach (var file in RepositoryFiles.Files("src", "appsettings*.json"))
        {
            File.ReadAllText(file).ShouldNotContain("APPLICATIONINSIGHTS_CONNECTION_STRING", Case.Sensitive, file);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-021/US-4/S3")]
    public void MainBicep_DoesNotTouchTheFunctionAppInsightsSetting()
    {
        var main = RepositoryFiles.Read("infra/main.bicep");
        var function = RepositoryFiles.Read("infra/modules/functionApp.bicep");

        main.ShouldContain("appInsightsConnectionString: aiAppInsights.outputs.connectionString");
        function.ShouldContain("APPLICATIONINSIGHTS_CONNECTION_STRING: appInsightsConnectionString");
    }
}
