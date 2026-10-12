using System.Net;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;

namespace AIAnimalFind.Web.UnitTests.Auth;

public sealed class ClientIpForwardingHandlerTests
{
    private static async Task<RecordedRequest> SendAsync(HttpContext? context, Action<HttpRequestMessage>? tweak = null)
    {
        var accessor = new HttpContextAccessor { HttpContext = context };
        var inner = StubHttpMessageHandler.Responding(HttpStatusCode.NoContent);
        var handler = new ClientIpForwardingHandler(accessor) { InnerHandler = inner };
        using var invoker = new HttpMessageInvoker(handler);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://auth.test/api/auth/me");
        tweak?.Invoke(request);

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        return inner.Requests.ShouldHaveSingleItem();
    }

    private static DefaultHttpContext ContextWithIp(string ip)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        return context;
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S8")]
    [InlineData("203.0.113.9", "203.0.113.9")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("::ffff:203.0.113.9", "203.0.113.9")]
    [InlineData("::1", "::1")]
    public async Task SendAsync_WithRemoteAddress_SetsXForwardedFor(string ip, string expected)
    {
        var request = await SendAsync(ContextWithIp(ip));

        request.Headers["X-Forwarded-For"].ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public async Task SendAsync_IncomingForwardedFor_IsNeverCopiedAndIsReplaced()
    {
        var context = ContextWithIp("203.0.113.9");
        context.Request.Headers["X-Forwarded-For"] = "198.51.100.1";

        var request = await SendAsync(context, r => r.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.77"));

        request.Headers["X-Forwarded-For"].ShouldBe("203.0.113.9");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public async Task SendAsync_WithoutHttpContext_SendsNoForwardedFor()
    {
        var request = await SendAsync(null, r => r.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.77"));

        request.Headers.ShouldNotContainKey("X-Forwarded-For");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public async Task SendAsync_ContextWithoutRemoteAddress_SendsNoForwardedFor()
    {
        var request = await SendAsync(new DefaultHttpContext());

        request.Headers.ShouldNotContainKey("X-Forwarded-For");
    }
}
