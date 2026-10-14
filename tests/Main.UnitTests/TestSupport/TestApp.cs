using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Main.UnitTests.TestSupport;

/// <summary>
/// Builds a never-started <see cref="WebApplication"/> from an empty builder: no configuration files, no environment variables, no
/// Azure and no server. Used to inspect the endpoints a setup method maps and to generate the OpenAPI document.
/// </summary>
internal static class TestApp
{
    public static WebApplication Create(string environmentName, Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { EnvironmentName = environmentName });
        builder.Services.AddRouting();
        // WebApplication reads the server features while it is constructed; the server is never started.
        builder.Services.AddSingleton(CreateServerStub());
        configureServices?.Invoke(builder.Services);
        return builder.Build();
    }

    private static IServer CreateServerStub()
    {
        var server = new Mock<IServer>();
        server.SetupGet(s => s.Features).Returns(new FeatureCollection());
        return server.Object;
    }

    public static List<RouteEndpoint> Endpoints(WebApplication app) =>
        ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToList();

    public static bool AllowsAnonymous(Endpoint endpoint) => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
}
