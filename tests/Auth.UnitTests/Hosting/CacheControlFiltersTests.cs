using Auth.Api.Hosting;
using Microsoft.AspNetCore.Http;

namespace Auth.UnitTests.Hosting;

public sealed class CacheControlFiltersTests
{
    private static async Task<(HttpContext Context, int Calls)> RunAsync(IEndpointFilter filter)
    {
        var context = new DefaultHttpContext();
        var calls = 0;

        await filter.InvokeAsync(
            new DefaultEndpointFilterInvocationContext(context),
            _ =>
            {
                calls++;
                return ValueTask.FromResult<object?>(null);
            });

        return (context, calls);
    }

    [Fact]
    [Trait("AC", "NFR-Security")]
    public async Task NoStoreFilter_Invoked_SetsNoStoreAndContinues()
    {
        var (context, calls) = await RunAsync(new NoStoreFilter());

        context.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        context.Response.Headers.Pragma.ToString().ShouldBe("no-cache");
        calls.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "US-12/S1")]
    public async Task PublicCacheFilter_Invoked_SetsPublicCacheForFiveMinutesAndContinues()
    {
        var (context, calls) = await RunAsync(new PublicCacheFilter(TimeSpan.FromMinutes(5)));

        context.Response.Headers.CacheControl.ToString().ShouldBe("public, max-age=300");
        calls.ShouldBe(1);
    }
}
