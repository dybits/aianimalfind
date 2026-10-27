using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Auth.Account;
using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.Main;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace AIAnimalFind.Web.UnitTests.Auth.Account;

/// <summary>The account client is composed like the other Auth clients and works with or without the others registered first.</summary>
public sealed class AccountClientWiringTests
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
    public void AddWeb_RegistersTheAccountClient()
    {
        var services = Base();
        services.AddWeb(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AuthApi:BaseUrl"] = "https://localhost:7101/",
            ["MainApi:BaseUrl"] = "https://localhost:7301/",
        }).Build());
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IAuthAccountClient>().ShouldBeOfType<AuthAccountClient>();
    }

    [Fact]
    public void AddAuthAccountClient_WithoutTheOtherClients_StillResolves()
    {
        var services = Base();
        services.AddAuthAccountClient();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IAuthAccountClient>().ShouldBeOfType<AuthAccountClient>();
        scope.ServiceProvider.GetRequiredService<ISessionAccessToken>().ShouldBeOfType<SessionAccessToken>();
    }

    [Fact]
    public void AddAuthAccountClient_InEitherOrderWithTheUsersClient_Resolves()
    {
        foreach (var accountFirst in new[] { true, false })
        {
            var services = Base();
            if (accountFirst)
            {
                services.AddAuthAccountClient();
                services.AddAuthUsersClient();
            }
            else
            {
                services.AddAuthUsersClient();
                services.AddAuthAccountClient();
            }

            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();

            scope.ServiceProvider.GetRequiredService<IAuthAccountClient>().ShouldNotBeNull();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void TheHandler_HasNoCookiesAndNoRedirects()
    {
        var services = Base();
        services.AddAuthAccountClient();
        using var provider = services.BuildServiceProvider();

        var handler = provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(nameof(IAuthAccountClient));
        while (handler is DelegatingHandler delegating)
        {
            handler = delegating.InnerHandler!;
        }

        var sockets = handler.ShouldBeOfType<SocketsHttpHandler>();
        sockets.UseCookies.ShouldBeFalse();
        sockets.AllowAutoRedirect.ShouldBeFalse();
        WebHostingExtensions.CreateAccountHandler().AllowAutoRedirect.ShouldBeFalse();
    }

    [Fact]
    public void TheHandlerChain_ForwardsTheBrowserAddress()
    {
        var services = Base();
        services.AddAuthAccountClient();
        using var provider = services.BuildServiceProvider();

        var handler = provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(nameof(IAuthAccountClient));

        var types = new List<Type>();
        for (var current = handler; current is not null; current = (current as DelegatingHandler)?.InnerHandler)
        {
            types.Add(current.GetType());
        }

        types.ShouldContain(typeof(ClientIpForwardingHandler));
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Reliability")]
    public void TheClient_ReusesTheAuthApiOptions_NoNewConfigurationKey()
    {
        var services = Base();
        services.AddAuthAccountClient();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var http = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IAuthAccountClient));

        http.BaseAddress.ShouldBe(new Uri("https://localhost:7101/"));
        http.MaxResponseContentBufferSize.ShouldBe(64 * 1024);
    }
}
