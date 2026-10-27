using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>The users page shows emails, so its responses (page, redirects, the 403 and 503 answers) are never cached.</summary>
public sealed class UsersRouteHeadersTests
{
    private static async Task<DefaultHttpContext> RunAsync(string method, int status)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/admin/users";
        context.Request.Method = method;
        var response = RecordingResponseFeature.Install(context);
        var middleware = new NoStoreMiddleware(c =>
        {
            c.Response.StatusCode = status;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);
        await response.FireOnStartingAsync();
        return context;
    }

    [Theory]
    [Trait("AC", "FEAT-009/NFR-Privacy")]
    [InlineData("GET", 200)]
    [InlineData("POST", 200)]
    [InlineData("GET", 302)]
    [InlineData("GET", 503)]
    [InlineData("POST", 400)]
    [InlineData("GET", 429)]
    public async Task UsersRoute_IsNoStore_ForEveryMethodAndStatus(string method, int status)
    {
        var context = await RunAsync(method, status);

        context.Response.Headers.CacheControl.ToString().ShouldBe("no-store, no-cache");
        context.Response.Headers.Pragma.ToString().ShouldBe("no-cache");
    }
}
