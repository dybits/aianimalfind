using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.TestSupport;

/// <summary>
/// The real session authentication wiring of Web (<see cref="SessionAuthenticationExtensions.AddSessionAuthentication"/>) over a
/// <see cref="DefaultHttpContext"/>, with an ephemeral Data Protection key ring and a fake clock. No server, no network.
/// </summary>
internal sealed class SessionCookieHost : IDisposable
{
    private readonly ServiceProvider _services;

    private SessionCookieHost(ServiceProvider services, FakeTimeProvider time)
    {
        _services = services;
        Time = time;
    }

    public FakeTimeProvider Time { get; }

    public IServiceProvider Services => _services;

    public static SessionCookieHost Create(Action<IServiceCollection>? configure = null)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(time);
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddSessionAuthentication();

        // The cookie round trips never refresh: the coordinator answers "deferred" (keep the session) unless a test replaces it.
        var coordinator = new Mock<ISessionRefreshCoordinator>(MockBehavior.Strict);
        coordinator.Setup(c => c.RefreshAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Deferred(SessionRefreshResult.DeferredUnavailable));
        services.AddSingleton(coordinator.Object);
        configure?.Invoke(services);

        return new SessionCookieHost(services.BuildServiceProvider(), time);
    }

    /// <summary>A request context with a scoped service provider; <paramref name="cookies"/> are sent as the Cookie header.</summary>
    public DefaultHttpContext NewContext(string path = "/", string? query = null, IEnumerable<string>? cookies = null)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = _services.CreateScope().ServiceProvider,
        };
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost", 7201);
        context.Request.Path = path;
        if (query is not null)
        {
            context.Request.QueryString = new QueryString(query);
        }

        context.Response.Body = new MemoryStream();
        if (cookies is not null)
        {
            context.Request.Headers.Cookie = string.Join("; ", cookies);
        }

        return context;
    }

    /// <summary>The <c>name=value</c> pairs of the Set-Cookie headers of a response (what a browser would send back).</summary>
    public static IReadOnlyList<string> CookiePairs(HttpContext context) =>
        context.Response.Headers.SetCookie.Select(header => header!.Split(';')[0]).ToList();

    public static async Task SignInAsync(HttpContext context, SessionTicket ticket) =>
        await context.SignInAsync(SessionCookie.Scheme, ticket.Principal, ticket.Properties);

    public void Dispose() => _services.Dispose();
}
