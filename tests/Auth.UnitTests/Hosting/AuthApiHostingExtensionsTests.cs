using System.Net;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Auth.UnitTests.Hosting;

public sealed class AuthApiHostingExtensionsTests
{
    [Fact]
    [Trait("AC", "NFR-Security")]
    public void ConfigureKestrel_Options_HidesTheServerHeaderAndLimitsTheBodyTo8Kilobytes()
    {
        var options = new KestrelServerOptions();

        AuthApiHostingExtensions.ConfigureKestrel(options);

        options.AddServerHeader.ShouldBeFalse();
        options.Limits.MaxRequestBodySize.ShouldBe(8192);
    }

    [Fact]
    [Trait("AC", "BR-11")]
    public void GetClientIp_NoHttpContext_IsUnknown()
    {
        HttpContextClientIpAccessor.GetClientIp(null).ShouldBe("unknown");
    }

    [Fact]
    [Trait("AC", "BR-11")]
    public void GetClientIp_RemoteAddress_IsReturned()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.7");

        new HttpContextClientIpAccessor(new HttpContextAccessor { HttpContext = context }).GetClientIp().ShouldBe("203.0.113.7");
    }
}
