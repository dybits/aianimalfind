using System.Text;
using System.Text.Json;
using AIAnimalFind.Web.Auth;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>QA edge cases for <c>POST /account/google</c>: hostile bodies and headers, slow and chunked uploads, parallel sign-ins.</summary>
public sealed class GoogleEndpointEdgeCaseTests
{
    private const string IdToken = "eyJhbGciOiJSUzI1NiJ9.google-payload.google-signature";
    private const string Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";

    private readonly Mock<IAntiforgery> _antiforgery = new();
    private readonly Mock<ISignInService> _signIn = new(MockBehavior.Strict);

    private static DefaultHttpContext NewContext(string body)
    {
        var http = new DefaultHttpContext();
        http.Request.Method = "POST";
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("localhost", 7201);
        http.Request.ContentType = "application/json";
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        return http;
    }

    private static string Body(string? idToken = IdToken, string? verifier = Verifier) =>
        JsonSerializer.Serialize(new { idToken, nonceVerifier = verifier });

    private async Task<(int Status, string Raw)> RunAsync(DefaultHttpContext http)
    {
        var result = await GoogleSignInEndpoint.HandleAsync(http, _antiforgery.Object, _signIn.Object);
        http.Response.Body = new MemoryStream();
        await result.ExecuteAsync(http);
        http.Response.Body.Position = 0;
        var raw = await new StreamReader(http.Response.Body).ReadToEndAsync(TestContext.Current.CancellationToken);
        return (http.Response.StatusCode, raw);
    }

    private void VerifyNoAuthCall() => _signIn.Verify(
        s => s.SignInWithGoogleAsync(It.IsAny<HttpContext>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
        Times.Never);

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S3")]
    [InlineData("dBjftJeZ4CVP+mB92K27uhbUJU1p1r_wW1gFWFOEjXk")]
    [InlineData("dBjftJeZ4CVP/mB92K27uhbUJU1p1r_wW1gFWFOEjXk")]
    [InlineData("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk=")]
    [InlineData("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjX")]
    [InlineData("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXkk")]
    [InlineData("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjX\n")]
    [InlineData(" dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk")]
    [InlineData("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXé")]
    [InlineData("١٢٣٤٥٦٧٨٩١٢٣٤٥٦٧٨٩١٢٣٤٥٦٧٨٩١٢٣٤٥٦٧٨٩١٢٣٤٥٦٧")]
    public async Task HandleAsync_VerifierThatIsNotExactly43Base64UrlCharacters_Returns400WithoutCallingAuth(string verifier)
    {
        var (status, raw) = await RunAsync(NewContext(Body(verifier: verifier)));

        status.ShouldBe(400);
        raw.ShouldNotContain(verifier.Trim());
        VerifyNoAuthCall();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S3")]
    [InlineData("""{"idToken":123,"nonceVerifier":"dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"}""")]
    [InlineData("""{"idToken":["a"],"nonceVerifier":"dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"}""")]
    [InlineData("""{"idToken":{"a":1},"nonceVerifier":"dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"}""")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("\"just a string\"")]
    [InlineData("true")]
    [InlineData("{")]
    [InlineData("{\"idToken\":\"a\",")]
    [InlineData("﻿{}")]
    public async Task HandleAsync_BodiesThatAreNotTheExpectedObject_Return400AndNeverCrash(string body)
    {
        var (status, raw) = await RunAsync(NewContext(body));

        status.ShouldBe(400);
        using var document = JsonDocument.Parse(raw);
        document.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(["message"]);
        VerifyNoAuthCall();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S3")]
    [InlineData("https://LOCALHOST:7201", true)]
    [InlineData("https://localhost:7201", true)]
    [InlineData("https://localhost:7201/", false)]
    [InlineData("http://localhost:7201", false)]
    [InlineData("https://localhost", false)]
    [InlineData("https://localhost:7202", false)]
    [InlineData("https://localhost.evil.example:7201", false)]
    [InlineData("https://evil.example", false)]
    [InlineData("null", false)]
    [InlineData("", false)]
    public async Task HandleAsync_OriginHeader_MustBeExactlyThisSite(string origin, bool accepted)
    {
        var http = NewContext(Body());
        http.Request.Headers.Origin = origin;
        _signIn.Setup(s => s.SignInWithGoogleAsync(http, IdToken, Verifier, null, It.IsAny<CancellationToken>())).ReturnsAsync(new SignInOutcome.Succeeded("/account"));

        var (status, _) = await RunAsync(http);

        status.ShouldBe(accepted ? 200 : 400);
        if (!accepted)
        {
            VerifyNoAuthCall();
        }
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S3")]
    [InlineData("same-origin", true)]
    [InlineData("Same-Origin", true)]
    [InlineData("same-site", false)]
    [InlineData("cross-site", false)]
    [InlineData("none", false)]
    [InlineData("", false)]
    public async Task HandleAsync_FetchSiteHeader_MustSaySameOriginWhenPresent(string site, bool accepted)
    {
        var http = NewContext(Body());
        http.Request.Headers["Sec-Fetch-Site"] = site;
        _signIn.Setup(s => s.SignInWithGoogleAsync(http, IdToken, Verifier, null, It.IsAny<CancellationToken>())).ReturnsAsync(new SignInOutcome.Succeeded("/account"));

        (await RunAsync(http)).Status.ShouldBe(accepted ? 200 : 400);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task HandleAsync_BodyDeliveredOneByteAtATimeWithoutContentLength_IsReadCompletely()
    {
        var http = NewContext(string.Empty);
        http.Request.Body = new TrickleStream(Encoding.UTF8.GetBytes(Body()));
        _signIn.Setup(s => s.SignInWithGoogleAsync(http, IdToken, Verifier, null, It.IsAny<CancellationToken>())).ReturnsAsync(new SignInOutcome.Succeeded("/account"));

        var (status, _) = await RunAsync(http);

        status.ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task HandleAsync_ChunkedBodyThatGrowsPastEightKilobytes_Returns413WithoutCallingAuth()
    {
        var http = NewContext(string.Empty);
        http.Request.Body = new TrickleStream(new byte[(8 * 1024) + 1], chunk: 1000);

        var (status, raw) = await RunAsync(http);

        status.ShouldBe(413);
        raw.ShouldContain(UiText.ReloadAndTryAgain);
        VerifyNoAuthCall();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task HandleAsync_AuthAnswersWithATextThatCouldLeak_OnlyTheFixedMessageComesBack()
    {
        // Summary comes from UiText in every real path; this proves the endpoint adds nothing of its own and keeps one shape.
        var http = NewContext(Body());
        _signIn.Setup(s => s.SignInWithGoogleAsync(http, IdToken, Verifier, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SignInOutcome.Failed(new AuthFailure(AuthFailureKind.GoogleRejected, null, new Dictionary<string, string>())));

        var (status, raw) = await RunAsync(http);

        status.ShouldBe(401);
        using var document = JsonDocument.Parse(raw);
        document.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(["message"]);
        document.RootElement.GetProperty("message").GetString().ShouldBe(UiText.Unavailable);
        http.Response.ContentLength.ShouldBe(Encoding.UTF8.GetByteCount(raw));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task HandleAsync_FortySignInsAtOnce_EachForwardsItsOwnProofAndGetsItsOwnAnswer()
    {
        // No shared state between attempts: a token or verifier must never end up in another person's request.
        _signIn.Setup(s => s.SignInWithGoogleAsync(It.IsAny<HttpContext>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(async (HttpContext _, string token, string verifier, string? _, CancellationToken _) =>
            {
                await Task.Yield();
                return new SignInOutcome.Succeeded("/account?for=" + token[^3..] + verifier[^2..]);
            });

        var runs = Enumerable.Range(0, 40).Select(i =>
        {
            var token = $"{IdToken}.{i:D3}";
            var verifier = Verifier[..41] + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
            return (Expected: "/account?for=" + token[^3..] + verifier[^2..], Task: Task.Run(() => RunAsync(NewContext(Body(token, verifier))), TestContext.Current.CancellationToken));
        }).ToList();

        await Task.WhenAll(runs.Select(r => r.Task)).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        foreach (var run in runs)
        {
            using var document = JsonDocument.Parse((await run.Task).Raw);
            document.RootElement.GetProperty("redirectUrl").GetString().ShouldBe(run.Expected);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S3")]
    [InlineData(8192, 400)]
    [InlineData(8193, 413)]
    public async Task HandleAsync_DeclaredContentLength_IsRefusedOnlyAboveEightKilobytes(int declared, int expectedStatus)
    {
        // 8192 is allowed by the size rule (the body is then judged on its shape: an empty object is not a sign-in request).
        var http = NewContext("{}");
        http.Request.ContentLength = declared;

        var (status, _) = await RunAsync(http);

        status.ShouldBe(expectedStatus);
        VerifyNoAuthCall();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task HandleAsync_TheServersOwnBodyLimit_IsLoweredToEightKilobytesForThisRequest()
    {
        var http = NewContext(Body());
        var limit = new FakeBodyLimit { MaxRequestBodySize = 30 * 1024 * 1024 };
        http.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>(limit);
        _signIn.Setup(s => s.SignInWithGoogleAsync(http, IdToken, Verifier, null, It.IsAny<CancellationToken>())).ReturnsAsync(new SignInOutcome.Succeeded("/account"));

        await RunAsync(http);

        limit.MaxRequestBodySize.ShouldBe(8 * 1024);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S3")]
    [InlineData(2047, true)]
    [InlineData(2048, true)]
    [InlineData(2049, false)]
    public async Task HandleAsync_ReturnUrlLength_BoundaryIs2048(int length, bool accepted)
    {
        var returnUrl = "/" + new string('a', length - 1);
        var http = NewContext(JsonSerializer.Serialize(new { idToken = IdToken, nonceVerifier = Verifier, returnUrl }));
        _signIn.Setup(s => s.SignInWithGoogleAsync(http, IdToken, Verifier, returnUrl, It.IsAny<CancellationToken>())).ReturnsAsync(new SignInOutcome.Succeeded("/account"));

        (await RunAsync(http)).Status.ShouldBe(accepted ? 200 : 400);
    }

    private sealed class FakeBodyLimit : Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;

        public long? MaxRequestBodySize { get; set; }
    }

    /// <summary>A request body that hands out a few bytes per read and has no length, like a slow or chunked upload.</summary>
    private sealed class TrickleStream(byte[] data, int chunk = 1) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var n = Math.Min(Math.Min(chunk, buffer.Length), data.Length - _position);
            data.AsSpan(_position, n).CopyTo(buffer);
            _position += n;
            return n;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.FromResult(Read(buffer.Span));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
