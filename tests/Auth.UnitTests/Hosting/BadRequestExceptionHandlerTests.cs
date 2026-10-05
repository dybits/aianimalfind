using System.Text.Json;
using Auth.Api.Features.Register;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Hosting;

public sealed class BadRequestExceptionHandlerTests
{
    private static readonly JsonSerializerOptions _strictWeb = new(JsonSerializerOptions.Web)
    {
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict,
    };

    private static async Task<(bool Handled, DefaultHttpContext Context, JsonDocument? Body)> HandleAsync(Exception exception)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthProblemDetails();
        await using var provider = services.BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = provider, TraceIdentifier = "trace-7" };
        context.Request.Headers.Accept = "application/json";
        context.Response.Body = new MemoryStream();
        var handler = new BadRequestExceptionHandler(provider.GetRequiredService<IProblemDetailsService>());

        var handled = await handler.TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

        context.Response.Body.Position = 0;
        var body = context.Response.Body.Length == 0 ? null : await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        return (handled, context, body);
    }

    private static BadHttpRequestException BadRequestFor(string json)
    {
        var inner = Should.Throw<JsonException>(() => JsonSerializer.Deserialize<RegisterRequest>(json, _strictWeb));
        return new BadHttpRequestException("Failed to read parameter.", StatusCodes.Status400BadRequest, inner);
    }

    [Theory]
    [InlineData("{\"email\":123,\"password\":\"x\"}", "email")]
    [InlineData("{\"email\":\"a@b.co\",\"password\":5}", "password")]
    [InlineData("{\"email\":true}", "email")]
    [InlineData("{\"email\":[\"a\"]}", "email")]
    [Trait("AC", "US-4/S5")]
    public async Task Handle_FieldOfTheWrongType_Returns400NamingTheFieldButNotTheValue(string json, string field)
    {
        var (handled, context, body) = await HandleAsync(BadRequestFor(json));

        handled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(400);
        var root = body.ShouldNotBeNull().RootElement;
        root.GetProperty("detail").GetString().ShouldBe($"The field '{field}' has a value of the wrong type.");
        root.GetProperty("status").GetInt32().ShouldBe(400);
        root.GetProperty("traceId").GetString().ShouldNotBeNullOrEmpty();
        root.GetRawText().ShouldNotContain("123", Case.Sensitive);
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("{\"email\":")]
    [Trait("AC", "US-4/S5")]
    public async Task Handle_MalformedJsonOrNotAnObject_Returns400WithAGenericJsonDetail(string json)
    {
        var (handled, _, body) = await HandleAsync(BadRequestFor(json));

        handled.ShouldBeTrue();
        body.ShouldNotBeNull().RootElement.GetProperty("detail").GetString().ShouldBe(BadRequestExceptionHandler.NotJsonDetail);
    }

    [Fact]
    [Trait("AC", "US-4/S5")]
    public async Task Handle_PathOfAnUnknownMember_IsNotEchoed()
    {
        var inner = new JsonException("m", "$.<script>alert(1)</script>", 1, 2);
        var exception = new BadHttpRequestException("x", StatusCodes.Status400BadRequest, inner);

        var (_, _, body) = await HandleAsync(exception);

        var detail = body.ShouldNotBeNull().RootElement.GetProperty("detail").GetString();
        detail.ShouldBe(BadRequestExceptionHandler.NotJsonDetail);
        detail.ShouldNotBeNull().ShouldNotContain("script");
    }

    [Fact]
    [Trait("AC", "US-4/S5")]
    public async Task Handle_NestedPathOfAKnownField_NamesOnlyTheField()
    {
        var inner = new JsonException("m", "$.email[0].secret", 1, 2);

        var (_, _, body) = await HandleAsync(new BadHttpRequestException("x", StatusCodes.Status400BadRequest, inner));

        body.ShouldNotBeNull().RootElement.GetProperty("detail").GetString().ShouldBe("The field 'email' has a value of the wrong type.");
    }

    [Fact]
    [Trait("AC", "NFR-Security")]
    public async Task Handle_BodyTooLarge_Returns413WithTheSameDetailAsTheContentLengthCheck()
    {
        var (handled, context, body) = await HandleAsync(new BadHttpRequestException("limit", StatusCodes.Status413PayloadTooLarge));

        handled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(413);
        body.ShouldNotBeNull().RootElement.GetProperty("detail").GetString().ShouldBe("The request body is larger than the allowed limit.");
    }

    [Fact]
    [Trait("AC", "US-4/S5")]
    public async Task Handle_WrongContentType_Returns415WithADetail()
    {
        var (_, context, body) = await HandleAsync(new BadHttpRequestException("type", StatusCodes.Status415UnsupportedMediaType));

        context.Response.StatusCode.ShouldBe(415);
        body.ShouldNotBeNull().RootElement.GetProperty("detail").GetString().ShouldBe("The request content type must be application/json.");
    }

    [Fact]
    [Trait("AC", "US-4/S5")]
    public async Task Handle_BadRequestWithoutAJsonCause_Returns400WithAGenericDetail()
    {
        var (_, _, body) = await HandleAsync(new BadHttpRequestException("x", StatusCodes.Status400BadRequest));

        body.ShouldNotBeNull().RootElement.GetProperty("detail").GetString().ShouldBe("The request could not be read.");
    }

    [Fact]
    [Trait("AC", "BR-8")]
    public async Task Handle_AnyOtherException_IsLeftToTheDefaultErrorHandling()
    {
        var (handled, context, body) = await HandleAsync(new InvalidOperationException("secret detail"));

        handled.ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(200);
        body.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "BR-8")]
    public void AddAuthProblemDetails_Registered_ClientMistakesAreNotLoggedAsServerErrors()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthProblemDetails();
        using var provider = services.BuildServiceProvider();
        var callback = provider.GetRequiredService<IOptions<ExceptionHandlerOptions>>().Value.SuppressDiagnosticsCallback.ShouldNotBeNull();

        callback(new ExceptionHandlerSuppressDiagnosticsContext { HttpContext = new DefaultHttpContext(), Exception = new BadHttpRequestException("x", 400), ExceptionHandledBy = ExceptionHandledType.ExceptionHandlerService }).ShouldBeTrue();
        callback(new ExceptionHandlerSuppressDiagnosticsContext { HttpContext = new DefaultHttpContext(), Exception = new InvalidOperationException(), ExceptionHandledBy = ExceptionHandledType.Unhandled }).ShouldBeFalse();
    }
}
