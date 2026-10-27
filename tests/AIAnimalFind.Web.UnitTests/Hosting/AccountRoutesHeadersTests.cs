using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>
/// The delete-account pages and the confirmation are never cached (FEAT-010): the Back button after the deletion must not bring the form back, and
/// a stored confirmation must not outlive the session. The middleware marks every page, whatever the method and status.
/// </summary>
public sealed class AccountRoutesHeadersTests
{
    private static async Task<DefaultHttpContext> RunAsync(string path, string method, int status)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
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
    [Trait("AC", "FEAT-010/NFR-Privacy")]
    [InlineData("/account/delete", "GET", 200)]
    [InlineData("/account/delete", "POST", 200)]
    [InlineData("/account/delete", "POST", 302)]
    [InlineData("/account/delete", "POST", 400)]
    [InlineData("/account/delete", "POST", 429)]
    [InlineData("/account/delete", "GET", 503)]
    [InlineData("/account/deleted", "GET", 200)]
    [InlineData("/account/deleted", "GET", 302)]
    public async Task AccountRoutes_AreNoStore_ForEveryMethodAndStatus(string path, string method, int status)
    {
        var context = await RunAsync(path, method, status);

        context.Response.Headers.CacheControl.ToString().ShouldBe("no-store, no-cache");
        context.Response.Headers.Pragma.ToString().ShouldBe("no-cache");
    }
}
