using Main.Api.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Main.UnitTests.TestSupport;

/// <summary>Services and contexts for tests of the hosting pieces that write responses.</summary>
internal static class ApiServices
{
    /// <summary>A provider with logging, ProblemDetails (and the exception handler) and metrics, as the real host has them.</summary>
    public static ServiceProvider Build(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        services.AddMainProblemDetails();
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    /// <summary>A context that reads JSON, writes to memory and resolves services from <paramref name="provider"/>.</summary>
    public static DefaultHttpContext Context(IServiceProvider provider, string traceIdentifier = "trace-1")
    {
        var context = new DefaultHttpContext { RequestServices = provider, TraceIdentifier = traceIdentifier };
        context.Request.Headers.Accept = "application/json";
        context.Response.Body = new MemoryStream();
        return context;
    }

    public static async Task<System.Text.Json.JsonDocument?> BodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return context.Response.Body.Length == 0
            ? null
            : await System.Text.Json.JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
    }
}
