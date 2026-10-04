using Auth.Api.Hosting;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;
using Moq;

namespace Auth.UnitTests.Hosting;

public sealed class OpenApiSetupTests
{
    private static async Task<List<RouteEndpoint>> MapDocsAsync(string environmentName)
    {
        await using var app = TestApp.Create(environmentName, services => services.AddAuthOpenApi());

        app.MapAuthApiDocs();

        return TestApp.Endpoints(app);
    }

    private static string[] Patterns(List<RouteEndpoint> endpoints) =>
        [.. endpoints.Select(endpoint => endpoint.RoutePattern.RawText ?? string.Empty)];

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Production", false)]
    [InlineData("Staging", false)]
    [InlineData("Testing", false)]
    [Trait("AC", "US-3/S5")]
    public void IsDocumentationEnabled_Environment_OnlyDevelopmentEnablesDocs(string environmentName, bool expected)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(environmentName);

        OpenApiSetup.IsDocumentationEnabled(environment.Object).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "US-3/S5")]
    public async Task MapAuthApiDocs_Development_MapsOpenApiDocumentAndScalarAnonymously()
    {
        var endpoints = await MapDocsAsync(Environments.Development);

        var patterns = Patterns(endpoints);
        patterns.ShouldContain(route => route.Contains("openapi", StringComparison.OrdinalIgnoreCase));
        patterns.ShouldContain(route => route.Contains("scalar", StringComparison.OrdinalIgnoreCase));
        endpoints.ShouldAllBe(endpoint => TestApp.AllowsAnonymous(endpoint));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [Trait("AC", "US-3/S5")]
    public async Task MapAuthApiDocs_OtherEnvironments_MapsNothing(string environmentName)
    {
        var endpoints = await MapDocsAsync(environmentName);

        endpoints.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void Configure_Options_RequestsOpenApi30()
    {
        var options = new OpenApiOptions();

        OpenApiSetup.Configure(options);

        options.OpenApiVersion.ShouldBe(OpenApiSpecVersion.OpenApi3_0);
    }
}
