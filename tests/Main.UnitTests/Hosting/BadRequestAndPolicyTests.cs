using Main.Api.Hosting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Moq;

namespace Main.UnitTests.Hosting;

/// <summary>The handler for unreadable requests, the authorization policy and the no-store filter.</summary>
public sealed class BadRequestAndPolicyTests
{
    private readonly Mock<IProblemDetailsService> _problems = new();

    private BadRequestExceptionHandler Handler()
    {
        _problems.Setup(p => p.TryWriteAsync(It.IsAny<ProblemDetailsContext>())).ReturnsAsync(true);
        return new BadRequestExceptionHandler(_problems.Object);
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Errors")]
    [InlineData(413, BadRequestExceptionHandler.TooLargeDetail)]
    [InlineData(415, BadRequestExceptionHandler.UnsupportedMediaTypeDetail)]
    [InlineData(400, BadRequestExceptionHandler.UnreadableDetail)]
    [InlineData(408, BadRequestExceptionHandler.UnreadableDetail)]
    public async Task Handler_BadRequest_IsAProblemWithAFixedSentence(int status, string detail)
    {
        var context = new DefaultHttpContext();
        ProblemDetailsContext? written = null;
        _problems.Setup(p => p.TryWriteAsync(It.IsAny<ProblemDetailsContext>()))
            .Callback<ProblemDetailsContext>(c => written = c)
            .ReturnsAsync(true);

        var handled = await new BadRequestExceptionHandler(_problems.Object)
            .TryHandleAsync(context, new BadHttpRequestException("secret-field-name=value", status), CancellationToken.None);

        handled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(status);
        written.ShouldNotBeNull().ProblemDetails.Status.ShouldBe(status);
        written.ProblemDetails.Detail.ShouldBe(detail);
        written.ProblemDetails.Detail.ShouldNotBeNull().ShouldNotContain("secret");
    }

    [Fact]
    public async Task Handler_AnythingElse_IsNotHandled()
    {
        var handler = Handler();

        (await handler.TryHandleAsync(new DefaultHttpContext(), new InvalidOperationException("x"), CancellationToken.None)).ShouldBeFalse();
        _problems.Verify(p => p.TryWriteAsync(It.IsAny<ProblemDetailsContext>()), Times.Never);
    }

    [Fact]
    public async Task Handler_NullArguments_Throw()
    {
        var handler = Handler();

        await Should.ThrowAsync<ArgumentNullException>(async () => await handler.TryHandleAsync(null!, new InvalidOperationException(), CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(async () => await handler.TryHandleAsync(new DefaultHttpContext(), null!, CancellationToken.None));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public void Policy_Authenticated_NeedsASignedInCallerWithTheJwtScheme()
    {
        var options = new AuthorizationOptions();

        MainPolicies.Configure(options);

        var policy = options.GetPolicy(MainPolicies.Authenticated).ShouldNotBeNull();
        policy.AuthenticationSchemes.ShouldBe([JwtBearerDefaults.AuthenticationScheme]);
        policy.Requirements.ShouldContain(r => r is Microsoft.AspNetCore.Authorization.Infrastructure.DenyAnonymousAuthorizationRequirement);
        Should.Throw<ArgumentNullException>(() => MainPolicies.Configure(null!));
    }

    [Fact]
    public async Task NoStoreFilter_SetsTheHeadersAndCallsNext()
    {
        var context = new DefaultHttpContext();
        var invocation = new DefaultEndpointFilterInvocationContext(context);
        var called = false;

        await new NoStoreFilter().InvokeAsync(invocation, _ => { called = true; return ValueTask.FromResult<object?>(null); });

        called.ShouldBeTrue();
        context.Response.Headers.CacheControl.ToString().ShouldBe("no-store");
        context.Response.Headers.Pragma.ToString().ShouldBe("no-cache");
    }
}
