using System.Net;
using AIAnimalFind.Web.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>Forwarded headers are the first middleware of Web (FEAT-018, US-3/S1): everything after them sees the corrected scheme and client address.</summary>
public sealed class ForwardedHeadersPipelineTests
{
    private static DefaultHttpContext Request(IServiceProvider services, string remote, string? proto, string? forwardedFor)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Features.Set<IHttpResponseFeature>(new CapturingResponseFeature());
        context.Request.Method = "GET";
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("web.test");
        context.Request.Path = "/zz-not-a-page";
        context.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        context.Response.Body = new MemoryStream();
        if (proto is not null)
        {
            context.Request.Headers["X-Forwarded-Proto"] = proto;
        }

        if (forwardedFor is not null)
        {
            context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        }

        return context;
    }

    [Fact]
    [Trait("AC", "FEAT-018/US-3/S1")]
    public async Task Hosted_ForwardedProtoHttps_FromATrustedPeer_ReachesTheSecurityHeaders_HstsIsSent()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(Program).Assembly.GetName().Name, EnvironmentName = "Production" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AuthApi:BaseUrl"] = "https://localhost:7101/",
            ["ForwardedHeaders:KnownIPNetworks:0"] = "10.0.0.0/8",
        });
        builder.Logging.ClearProviders();
        builder.Services.AddWeb(builder.Configuration);
        await using var app = builder.Build();
        app.UseWeb();
        var pipeline = ((IApplicationBuilder)app).Build();

        var behindTheIngress = Request(app.Services, "10.0.0.9", "https", "203.0.113.5");
        await pipeline(behindTheIngress);
        await ((CapturingResponseFeature)behindTheIngress.Features.Get<IHttpResponseFeature>()!).FireAsync();
        var direct = Request(app.Services, "203.0.113.50", "https", "203.0.113.5");
        await pipeline(direct);
        await ((CapturingResponseFeature)direct.Features.Get<IHttpResponseFeature>()!).FireAsync();

        behindTheIngress.Request.Scheme.ShouldBe("https");
        behindTheIngress.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.5"));
        behindTheIngress.Response.Headers.ContainsKey("Strict-Transport-Security").ShouldBeTrue("HSTS needs the corrected scheme: forwarded headers run before the security headers");
        direct.Request.Scheme.ShouldBe("http", "an untrusted peer cannot change the scheme");
        direct.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.50"));
        direct.Response.Headers.ContainsKey("Strict-Transport-Security").ShouldBeFalse();
    }

    /// <summary>A response feature that keeps the <c>OnStarting</c> callbacks so a test can run them (the in-memory context never starts a response).</summary>
    private sealed class CapturingResponseFeature : HttpResponseFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> _starting = [];

        public override void OnStarting(Func<object, Task> callback, object state) => _starting.Add((callback, state));

        public async Task FireAsync()
        {
            foreach (var (callback, state) in _starting)
            {
                await callback(state);
            }
        }
    }
}
