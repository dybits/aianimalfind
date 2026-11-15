using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Gateway.Api.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;
using Yarp.ReverseProxy.Model;

namespace Gateway.UnitTests;

/// <summary>
/// The gateway pipeline in memory: the shipped configuration, the real middleware order and the real route table, but no socket.
/// A request that reaches a proxy route is answered 200 with the cluster name instead of being forwarded; the keys of "Auth" come
/// from a stub document retriever.
/// </summary>
internal sealed class GatewayTestHost : IAsyncDisposable
{
    public const string Issuer = "https://localhost:7101";
    public const string Audience = "aianimalfind-api";
    public const string KeyId = "test-key-1";
    public const string ClusterHeader = "X-Test-Cluster";
    public const string RouteHeader = "X-Test-Route";
    public const string ClientIpHeader = "X-Test-Client-Ip";

    private readonly WebApplication _app;
    private readonly RequestDelegate _pipeline;

    private GatewayTestHost(WebApplication app, RequestDelegate pipeline, RSA key)
    {
        _app = app;
        _pipeline = pipeline;
        Key = key;
    }

    /// <summary>The private key of the stub "Auth".</summary>
    public RSA Key { get; }

    public IServiceProvider Services => _app.Services;

    /// <summary>A bare context with the services of the gateway and a readable response body.</summary>
    public DefaultHttpContext NewContext() => new()
    {
        RequestServices = _app.Services,
        Response = { Body = new MemoryStream() },
    };

    public static GatewayTestHost Create(IReadOnlyDictionary<string, string?>? settings = null, bool keysAvailable = true)
    {
        var key = RSA.Create(2048);
        var configuration = ShippedConfiguration(settings);

        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddGateway(configuration);
        builder.Services.AddSingleton<IDocumentRetriever>(new StubDocumentRetriever(keysAvailable ? Jwks(key, KeyId) : null));

        var app = builder.Build();

        var pipeline = new ApplicationBuilder(app.Services);
        pipeline.UseGatewayMiddleware();
        pipeline.Use(async (context, next) =>
        {
            // Past authentication, the rate limiter and authorization: a proxy route would forward now.
            if (context.GetEndpoint()?.Metadata.GetMetadata<RouteModel>() is { } route)
            {
                context.Response.Headers[ClusterHeader] = route.Config.ClusterId;
                context.Response.Headers[RouteHeader] = route.Config.RouteId;
                context.Response.Headers[ClientIpHeader] = GatewayRateLimiting.ClientIp(context);
                context.Response.StatusCode = StatusCodes.Status200OK;
                return;
            }

            await next(context);
        });
        pipeline.UseEndpoints(endpoints =>
        {
            endpoints.MapGatewayHealthChecks();
            endpoints.MapReverseProxy();
        });

        return new GatewayTestHost(app, pipeline.Build(), key);
    }

    /// <summary>The configuration files of the gateway as they are committed, with optional overrides on top.</summary>
    public static IConfiguration ShippedConfiguration(IReadOnlyDictionary<string, string?>? settings = null, bool development = true)
    {
        var builder = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "gateway.appsettings.json"), optional: false);

        if (development)
        {
            builder.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "gateway.appsettings.Development.json"), optional: false);
        }

        return builder.AddInMemoryCollection(settings ?? new Dictionary<string, string?>()).Build();
    }

    public async Task<TestResponse> SendAsync(
        string method,
        string path,
        string? token = null,
        string remoteIp = "198.51.100.10",
        string? forwardedFor = null)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        using var body = new MemoryStream();

        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = method;
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("gateway.test");
        context.Request.Path = path;
        context.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
        context.Response.Body = body;

        if (token is not null)
        {
            context.Request.Headers.Authorization = $"Bearer {token}";
        }

        if (forwardedFor is not null)
        {
            context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        }

        await _pipeline(context);

        return new TestResponse(
            context.Response.StatusCode,
            context.Response.Headers.ToDictionary(header => header.Key, header => header.Value.ToString(), StringComparer.OrdinalIgnoreCase),
            System.Text.Encoding.UTF8.GetString(body.ToArray()));
    }

    /// <summary>An access token as Auth issues it. Every part can be changed to make it invalid.</summary>
    public string Token(
        string[]? roles = null,
        string issuer = Issuer,
        string audience = Audience,
        string type = "at+jwt",
        string keyId = KeyId,
        RSA? signingKey = null,
        DateTime? expires = null)
    {
        var now = DateTime.UtcNow;
        var end = expires ?? now.AddMinutes(10);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            TokenType = type,
            NotBefore = end.AddMinutes(-20),
            IssuedAt = end.AddMinutes(-20),
            Expires = end,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = "11111111-1111-1111-1111-111111111111",
                ["role"] = roles ?? ["User"],
            },
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(signingKey ?? Key) { KeyId = keyId }, SecurityAlgorithms.RsaSha256),
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        Key.Dispose();
    }

    /// <summary>The public half of a key as a JWKS document.</summary>
    internal static string Jwks(RSA key, string keyId)
    {
        var parameters = key.ExportParameters(includePrivateParameters: false);
        return JsonSerializer.Serialize(new
        {
            keys = new[]
            {
                new
                {
                    kty = "RSA",
                    use = "sig",
                    alg = "RS256",
                    kid = keyId,
                    n = Base64UrlEncoder.Encode(parameters.Modulus),
                    e = Base64UrlEncoder.Encode(parameters.Exponent),
                },
            },
        });
    }

    private sealed class StubDocumentRetriever(string? document) : IDocumentRetriever
    {
        public Task<string> GetDocumentAsync(string address, CancellationToken cancel) =>
            document is null
                ? Task.FromException<string>(new AuthKeysUnavailableException("The Auth service could not be reached."))
                : Task.FromResult(document);
    }
}

internal sealed record TestResponse(int Status, IReadOnlyDictionary<string, string> Headers, string Body)
{
    public string? Cluster => Headers.GetValueOrDefault(GatewayTestHost.ClusterHeader);

    public string? Route => Headers.GetValueOrDefault(GatewayTestHost.RouteHeader);

    public string? ClientIp => Headers.GetValueOrDefault(GatewayTestHost.ClientIpHeader);
}
