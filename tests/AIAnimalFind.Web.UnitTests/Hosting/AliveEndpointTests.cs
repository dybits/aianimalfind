using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.Main;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>The probe endpoint of Web (FEAT-018, US-2): plain <c>Healthy</c>, anonymous, no dependency, no <c>/health</c>.</summary>
public sealed class AliveEndpointTests
{
    private static async Task<(int Status, string Body, string? ContentType, IHeaderDictionary Headers)> GetAsync(
        string path, Mock<IMainApiClient>? main = null, string host = "10.1.2.3")
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRouting();
        services.AddSingleton(new System.Diagnostics.DiagnosticListener("test"));
        services.AddSingleton<System.Diagnostics.DiagnosticSource>(sp => sp.GetRequiredService<System.Diagnostics.DiagnosticListener>());
        services.AddWebHealthChecks();
        services.AddSingleton((main ?? new Mock<IMainApiClient>(MockBehavior.Strict)).Object);
        await using var provider = services.BuildServiceProvider();

        var pipeline = new ApplicationBuilder(provider);
        pipeline.UseRouting();
        pipeline.UseEndpoints(endpoints => endpoints.MapWebHealthChecks());
        var run = pipeline.Build();

        var context = new DefaultHttpContext { RequestServices = provider };
        context.Request.Method = "GET";
        context.Request.Path = path;
        context.Request.Host = new HostString(host);
        context.Response.Body = new MemoryStream();
        await run(context);

        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        return (context.Response.StatusCode, await reader.ReadToEndAsync(), context.Response.ContentType, context.Response.Headers);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-2/S1")]
    public async Task Alive_Answers200_PlainHealthy_NotCached()
    {
        var (status, body, contentType, headers) = await GetAsync("/alive");

        status.ShouldBe(200);
        body.ShouldBe("Healthy");
        contentType.ShouldStartWith("text/plain");
        headers.CacheControl.ToString().ShouldContain("no-store");
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-2/S1")]
    public async Task Alive_WorksWithAnyHostHeaderOnThePodAddress_AndDiscloses_NothingInTheHeaders()
    {
        var (_, body, _, headers) = await GetAsync("/alive", host: "100.64.12.7");

        body.ShouldBe("Healthy");
        headers.Keys.Select(k => k.ToUpperInvariant()).ShouldNotContain("SERVER");
        headers.Keys.Select(k => k.ToUpperInvariant()).ShouldNotContain("X-POWERED-BY");
        headers.Values.SelectMany(v => v.ToArray()).ShouldAllBe(v => v != null && !v.Contains("AIAnimalFind", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-2/S2")]
    public async Task Alive_CallsNoDependency_EvenWhenMainWouldThrow()
    {
        var main = new Mock<IMainApiClient>(MockBehavior.Strict);

        var (status, _, _, _) = await GetAsync("/alive", main);

        status.ShouldBe(200);
        main.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-2/S3")]
    public async Task Health_IsNotMapped()
    {
        var (status, _, _, _) = await GetAsync("/health");

        status.ShouldBe(404);
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-2/S1")]
    public async Task Alive_IsMappedByTheWebPipeline_AnonymousAndAlone()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(Program).Assembly.GetName().Name, EnvironmentName = "Development" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["AuthApi:BaseUrl"] = "https://localhost:7101/" });
        builder.Logging.ClearProviders();
        builder.Services.AddWeb(builder.Configuration);
        await using var app = builder.Build();
        app.UseWeb();

        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().ToList();

        var alive = endpoints.Single(e => e.RoutePattern.RawText == "/alive");
        alive.Metadata.GetMetadata<IAllowAnonymous>().ShouldNotBeNull("anonymous on purpose: the platform probe has no credentials and the answer carries no data");
        alive.Metadata.GetMetadata<IAuthorizeData>().ShouldBeNull();
        endpoints.Select(e => e.RoutePattern.RawText).ShouldNotContain("/health");
    }

    [Fact]
    public void Mapping_NullArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => WebHealthChecks.AddWebHealthChecks(null!));
        Should.Throw<ArgumentNullException>(() => WebHealthChecks.MapWebHealthChecks(null!));
        WebHealthChecks.LivePath.ShouldBe("/alive");
    }
}
