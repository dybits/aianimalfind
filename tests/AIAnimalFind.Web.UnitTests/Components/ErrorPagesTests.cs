using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages;
using Bunit;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace AIAnimalFind.Web.UnitTests.Components;

public sealed class ErrorPagesTests : BunitContext
{
    private readonly FakeLogger<Error> _logger = new();

    public ErrorPagesTests()
    {
        Services.AddSingleton<ILogger<Error>>(_logger);
    }

    private sealed class ExceptionPathFeature(string path) : IExceptionHandlerPathFeature
    {
        public Exception Error { get; } = new InvalidOperationException("SECRET stack detail");

        public string Path { get; } = path;

        public Microsoft.AspNetCore.Http.Endpoint? Endpoint => null;

        public Microsoft.AspNetCore.Routing.RouteValueDictionary? RouteValues => null;
    }

    private static DefaultHttpContext Http(string? failedPath = null, int status = 500, string? query = null)
    {
        var context = new DefaultHttpContext { TraceIdentifier = "0HNEVERSHOWN:00000001" };
        context.Response.StatusCode = status;
        context.Request.Method = "GET";
        if (query is not null)
        {
            context.Request.QueryString = new QueryString(query);
        }

        if (failedPath is not null)
        {
            context.Features.Set<IExceptionHandlerPathFeature>(new ExceptionPathFeature(failedPath));
        }

        return context;
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S4")]
    [Trait("AC", "FEAT-004/US-7/S2")]
    public void Error_ShowsTheFixedTextAndReloadLinkWithoutAnyDetail()
    {
        var http = Http("/account");

        var cut = Render<Error>(parameters => parameters.AddCascadingValue(http));

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find("h1").TextContent.ShouldBe("Something went wrong");
        cut.Markup.ShouldContain(UiText.SomethingWentWrongLead);
        cut.Find("a[data-try-again]").GetAttribute("href").ShouldBe("/account");
        cut.Find("a[data-try-again]").TextContent.ShouldBe("Try again");
        cut.Markup.ShouldNotContain("SECRET");
        cut.Markup.ShouldNotContain("0HNEVERSHOWN");
        cut.Markup.ShouldNotContain("InvalidOperation");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S2")]
    public void Error_LogsTheRequestIdForSupportButNotTheException()
    {
        var http = Http("/account");

        Render<Error>(parameters => parameters.AddCascadingValue(http));

        var record = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(7501);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldContain("0HNEVERSHOWN:00000001");
        record.Message.ShouldNotContain("SECRET");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S4")]
    [InlineData("/login", null)]
    [InlineData("//evil.example", null)]
    [InlineData("https://evil.example", null)]
    [InlineData("/verify-email", null)]
    [InlineData("/not-found", null)]
    [InlineData("/admin", "/admin")]
    public void Error_TryAgainLink_OnlyPointsToSafeInAppPaths(string failedPath, string? expected)
    {
        var cut = Render<Error>(parameters => parameters.AddCascadingValue(Http(failedPath)));

        cut.FindAll("a[data-try-again]").SingleOrDefault()?.GetAttribute("href").ShouldBe(expected);
        (cut.FindAll("a[data-try-again]").Count == 1).ShouldBe(expected is not null);
        cut.Find("a:not([data-try-again])").GetAttribute("href").ShouldBe("/");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S4")]
    public void Error_TryAgainLink_NeverCarriesTheQuery_AndIsLeftOutForAPost()
    {
        var withQuery = Render<Error>(parameters => parameters.AddCascadingValue(Http("/admin", query: "?token=SECRET")));
        withQuery.Find("a[data-try-again]").GetAttribute("href").ShouldBe("/admin");
        withQuery.Markup.ShouldNotContain("SECRET");

        var post = Http("/admin");
        post.Request.Method = "POST";
        Render<Error>(parameters => parameters.AddCascadingValue(post)).FindAll("a[data-try-again]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S4")]
    public void Error_WithoutExceptionFeatureOrHttpContext_LinksHome()
    {
        Render<Error>(parameters => parameters.AddCascadingValue(Http())).Find("a").GetAttribute("href").ShouldBe("/");
        Render<Error>().Find("a").GetAttribute("href").ShouldBe("/");
        Render<Error>().FindAll("a[data-try-again]").ShouldBeEmpty();
        _logger.Collector.GetSnapshot().Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public void Error_RendersNoInlineScriptStyleOrHandler()
    {
        var cut = Render<Error>(parameters => parameters.AddCascadingValue(Http("/account")));

        cut.Markup.ShouldNotContain("<script");
        cut.Markup.ShouldNotContain("style=");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S4")]
    public void NotFound_For404_ShowsPageNotFound()
    {
        var cut = Render<NotFound>(parameters => parameters.AddCascadingValue(Http(status: 404)));

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find("h1").TextContent.ShouldBe("Page not found");
        cut.Find("p").TextContent.ShouldBe(UiText.NotFoundLead);
        cut.FindAll("a").Select(a => a.GetAttribute("href")).ShouldBe(["/listings", "/"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S4")]
    public void NotFound_WithoutHttpContext_ShowsPageNotFound()
    {
        Render<NotFound>().Find("h1").TextContent.ShouldBe("Page not found");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S4")]
    [InlineData(400)]
    [InlineData(403)]
    [InlineData(500)]
    public void NotFound_ForOtherEmptyErrorResponses_DoesNotClaimThePageIsMissing(int status)
    {
        var cut = Render<NotFound>(parameters => parameters.AddCascadingValue(Http(status: status)));

        cut.Find("h1").TextContent.ShouldBe("Something went wrong");
        cut.Markup.ShouldContain(UiText.SomethingWentWrongLead);
        cut.Markup.ShouldNotContain("Page not found");
    }
}
