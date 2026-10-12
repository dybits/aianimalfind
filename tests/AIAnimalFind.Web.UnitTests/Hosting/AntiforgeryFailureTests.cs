using System.Text;
using AIAnimalFind.Web.Hosting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;

namespace AIAnimalFind.Web.UnitTests.Hosting;

public sealed class AntiforgeryFailureTests
{
    private sealed class Feature(bool valid) : IAntiforgeryValidationFeature
    {
        public bool IsValid { get; } = valid;

        public Exception? Error { get; } = valid ? null : new AntiforgeryValidationException("A valid antiforgery token was not provided SECRET");
    }

    private static DefaultHttpContext Post(string path, IAntiforgeryValidationFeature? feature)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        if (feature is not null)
        {
            context.Features.Set(feature);
        }

        return context;
    }

    private static string Body(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S8")]
    [Trait("AC", "FEAT-004/US-8/S3")]
    [InlineData("/login")]
    [InlineData("/register")]
    public async Task InvokeAsync_FailedAntiforgeryOnAComponentPost_Is400WithTheGenericPageAndTheEndpointNeverRuns(string path)
    {
        var reached = false;
        var middleware = new AntiforgeryFailureMiddleware(_ => { reached = true; return Task.CompletedTask; });
        var context = Post(path, new Feature(valid: false));

        await middleware.InvokeAsync(context);

        reached.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(400);
        context.Response.ContentType.ShouldBe("text/html; charset=utf-8");
        var body = Body(context);
        body.ShouldContain("Something went wrong. Please reload the page and try again.");
        body.ShouldNotContain("antiforgery", Case.Insensitive);
        body.ShouldNotContain("token", Case.Insensitive);
        body.ShouldNotContain("SECRET");
        body.ShouldNotContain("<script", Case.Insensitive);
        body.ShouldNotContain("style=");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S8")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvokeAsync_ValidOrNoCheck_PassesThrough(bool withFeature)
    {
        var reached = false;
        var middleware = new AntiforgeryFailureMiddleware(_ => { reached = true; return Task.CompletedTask; });
        var context = Post("/login", withFeature ? new Feature(valid: true) : null);

        await middleware.InvokeAsync(context);

        reached.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(200);
        Body(context).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S8")]
    public async Task InvokeAsync_NullContext_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(async () => await new AntiforgeryFailureMiddleware(_ => Task.CompletedTask).InvokeAsync(null!));
        await Should.ThrowAsync<ArgumentNullException>(async () => await GenericErrorPage.WriteAsync(null!, 400));
    }
}
