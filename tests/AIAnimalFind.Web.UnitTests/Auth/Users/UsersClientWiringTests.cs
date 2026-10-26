using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Auth.Users;
using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.Main;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace AIAnimalFind.Web.UnitTests.Auth.Users;

/// <summary>The users client is composed like the other clients and works with or without the Main client registered first.</summary>
public sealed class UsersClientWiringTests
{
    private static ServiceCollection Base()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AuthApi:BaseUrl"] = "https://localhost:7101/", ["MainApi:BaseUrl"] = "https://localhost:7301/" })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddOptions<AuthApiOptions>().Bind(configuration.GetSection(AuthApiOptions.SectionName));
        return services;
    }

    [Fact]
    public void AddWeb_RegistersTheUsersClient()
    {
        var services = Base();
        services.AddWeb(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AuthApi:BaseUrl"] = "https://localhost:7101/",
            ["MainApi:BaseUrl"] = "https://localhost:7301/",
        }).Build());
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IAuthUsersClient>().ShouldBeOfType<AuthUsersClient>();
    }

    [Fact]
    public void AddAuthUsersClient_WithoutTheMainClient_StillResolves()
    {
        var services = Base();
        services.AddAuthUsersClient();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IAuthUsersClient>().ShouldBeOfType<AuthUsersClient>();
        scope.ServiceProvider.GetRequiredService<ISessionAccessToken>().ShouldBeOfType<SessionAccessToken>();
    }

    [Fact]
    public void AddAuthUsersClient_InEitherOrderWithTheMainClient_Resolves()
    {
        foreach (var usersFirst in new[] { true, false })
        {
            var services = Base();
            if (usersFirst)
            {
                services.AddAuthUsersClient();
                services.AddMainApiClient();
            }
            else
            {
                services.AddMainApiClient();
                services.AddAuthUsersClient();
            }

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();

            scope.ServiceProvider.GetRequiredService<IAuthUsersClient>().ShouldNotBeNull();
        }
    }

    [Fact]
    public void TheHandler_HasNoCookiesAndNoRedirects()
    {
        var services = Base();
        services.AddAuthUsersClient();
        using var provider = services.BuildServiceProvider();

        var factory = provider.GetRequiredService<IHttpMessageHandlerFactory>();
        var handler = factory.CreateHandler(nameof(IAuthUsersClient));
        var primary = Primary(handler);

        var sockets = primary.ShouldBeOfType<SocketsHttpHandler>();
        sockets.UseCookies.ShouldBeFalse();
        sockets.AllowAutoRedirect.ShouldBeFalse();
    }

    private static HttpMessageHandler Primary(HttpMessageHandler handler)
    {
        while (handler is DelegatingHandler delegating)
        {
            handler = delegating.InnerHandler!;
        }

        return handler;
    }

    [Fact]
    public void TheHandlerChain_ForwardsTheBrowserAddress()
    {
        var services = Base();
        services.AddAuthUsersClient();
        using var provider = services.BuildServiceProvider();

        var handler = provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(nameof(IAuthUsersClient));

        var types = new List<Type>();
        for (var current = handler; current is not null; current = (current as DelegatingHandler)?.InnerHandler)
        {
            types.Add(current.GetType());
        }

        types.ShouldContain(typeof(ClientIpForwardingHandler));
    }
}
