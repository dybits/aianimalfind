using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Auth.Infrastructure.Tokens;
using Auth.Infrastructure.UnverifiedRemoval;
using Auth.UnitTests.Erasure;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.UnverifiedRemoval;

/// <summary>
/// The question to Main (FEAT-040, ADR-0043). Only a 200 with the boolean <c>false</c> and the reason <c>None</c> is "unused"; everything else keeps the account.
/// A stub handler stands in for Main; nothing leaves the process.
/// </summary>
public sealed class MainRemovalCheckClientTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IServiceTokenIssuer> _tokens = new(MockBehavior.Strict);
    private readonly FakeLogger<MainRemovalCheckClient> _logger = new();
    private readonly StubHandler _handler = new();
    private readonly HttpClient _http;

    public MainRemovalCheckClientTests()
    {
        _http = new HttpClient(_handler) { BaseAddress = new Uri("https://main.test/"), MaxResponseContentBufferSize = MainRemovalCheckClient.MaxResponseBytes };
        _tokens.Setup(t => t.IssueRemovalCheckToken(_user)).Returns("check-token-1");
    }

    public void Dispose() => _http.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private MainRemovalCheckClient Client(TimeSpan? timeout = null)
    {
        var options = ErasureTestOptions.Valid();
        options.MainCallTimeout = timeout ?? TimeSpan.FromSeconds(10);
        return new MainRemovalCheckClient(_http, _tokens.Object, Options.Create(options), _time, _logger);
    }

    // --- the request ----------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task TheRequest_IsOneGetWithTheCheckTokenOnly_NoBodyNoCookie()
    {
        _handler.Respond(HttpStatusCode.OK, "{\"keep\":false,\"reason\":\"None\"}");

        var answer = await Client().CheckAsync(_user, Ct);

        answer.ShouldBe(RemovalCheckAnswer.Unused);
        var request = _handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Get);
        request.Uri.ToString().ShouldBe("https://main.test/internal/users/11111111-2222-3333-4444-555555555555/removal-check");
        request.Authorization.ShouldBe("Bearer check-token-1");
        request.HasBody.ShouldBeFalse();
        request.HasCookie.ShouldBeFalse();
        _tokens.Verify(t => t.IssueRemovalCheckToken(_user), Times.Once);
        _tokens.Verify(t => t.IssueErasureToken(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task EveryCall_MintsItsOwnFreshToken()
    {
        _tokens.SetupSequence(t => t.IssueRemovalCheckToken(_user)).Returns("t1").Returns("t2");
        _handler.Respond(HttpStatusCode.OK, "{\"keep\":false,\"reason\":\"None\"}");
        var client = Client();

        await client.CheckAsync(_user, Ct);
        await client.CheckAsync(_user, Ct);

        _handler.Requests.Select(request => request.Authorization).ShouldBe(["Bearer t1", "Bearer t2"]);
    }

    // --- the answers ----------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S6")]
    [InlineData("Listing", RemovalKeepReason.Listing)]
    [InlineData("ContactRequest", RemovalKeepReason.ContactRequest)]
    [InlineData("VerifiedInMain", RemovalKeepReason.VerifiedInMain)]
    public async Task AKeepAnswerWithAKnownReason_IsKeep(string reason, RemovalKeepReason expected)
    {
        _handler.Respond(HttpStatusCode.OK, "{\"keep\":true,\"reason\":\"" + reason + "\"}");

        (await Client().CheckAsync(_user, Ct)).ShouldBe(RemovalCheckAnswer.Keep(expected));
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S6")]
    [InlineData("{\"keep\":false,\"reason\":\"Listing\"}")]
    [InlineData("{\"keep\":false,\"reason\":\"ContactRequest\"}")]
    [InlineData("{\"keep\":false,\"reason\":\"VerifiedInMain\"}")]
    [InlineData("{\"keep\":false,\"reason\":\"Something\"}")]
    [InlineData("{\"keep\":false,\"reason\":\"none\"}")]
    [InlineData("{\"keep\":false,\"reason\":\"\"}")]
    [InlineData("{\"keep\":false,\"reason\":null}")]
    [InlineData("{\"keep\":false}")]
    [InlineData("{\"keep\":true,\"reason\":\"None\"}")]
    [InlineData("{\"keep\":true,\"reason\":\"Other\"}")]
    [InlineData("{\"keep\":true}")]
    [InlineData("{\"reason\":\"None\"}")]
    [InlineData("{\"keep\":null,\"reason\":\"None\"}")]
    [InlineData("{\"keep\":\"false\",\"reason\":\"None\"}")]
    [InlineData("{\"keep\":0,\"reason\":\"None\"}")]
    [InlineData("{\"keep\":[false],\"reason\":\"None\"}")]
    [InlineData("{\"keep\":false,\"reason\":[\"None\"]}")]
    [InlineData("[{\"keep\":false,\"reason\":\"None\"}]")]
    [InlineData("\"None\"")]
    [InlineData("null")]
    [InlineData("false")]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("not json")]
    [InlineData("<html>{\"keep\":false,\"reason\":\"None\"}</html>")]
    public async Task AnyBodyThatIsNotOneOfTheFourClearAnswers_IsUnclear(string body)
    {
        _handler.Respond(HttpStatusCode.OK, body);

        (await Client().CheckAsync(_user, Ct)).ShouldBe(RemovalCheckAnswer.Unclear);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task AUnusedBodyWithTheWrongMediaType_IsUnclear()
    {
        _handler.Respond(HttpStatusCode.OK, "{\"keep\":false,\"reason\":\"None\"}", mediaType: "text/html");

        (await Client().CheckAsync(_user, Ct)).ShouldBe(RemovalCheckAnswer.Unclear);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task AJsonMediaTypeWithACharsetParameter_IsRead()
    {
        _handler.Respond(HttpStatusCode.OK, "{\"keep\":false,\"reason\":\"None\"}", mediaType: "application/json; charset=utf-8");

        (await Client().CheckAsync(_user, Ct)).ShouldBe(RemovalCheckAnswer.Unused);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public async Task ABodyAbove16Kilobytes_IsUnclear_EvenWhenItStartsWithAnUnusedAnswer()
    {
        _handler.Respond(HttpStatusCode.OK, "{\"keep\":false,\"reason\":\"None\",\"padding\":\"" + new string('x', 17 * 1024) + "\"}");

        (await Client().CheckAsync(_user, Ct)).ShouldBe(RemovalCheckAnswer.Unclear);
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S6")]
    [InlineData(HttpStatusCode.Created)]
    [InlineData(HttpStatusCode.Accepted)]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.PartialContent)]
    [InlineData(HttpStatusCode.MovedPermanently)]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task AnyStatusButTwoHundred_EvenWithAnUnusedBody_IsUnclear_AndNoRedirectIsFollowed(HttpStatusCode status)
    {
        _handler.Respond(status, "{\"keep\":false,\"reason\":\"None\"}", location: "https://elsewhere.test/");

        (await Client().CheckAsync(_user, Ct)).ShouldBe(RemovalCheckAnswer.Unclear);

        _handler.Requests.ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task AConnectionFailure_IsUnclear_LoggedByTypeOnly()
    {
        _handler.Fail(new HttpRequestException("connection reset by main.internal.example with secret details"));

        (await Client().CheckAsync(_user, Ct)).ShouldBe(RemovalCheckAnswer.Unclear);

        var line = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        line.Id.Id.ShouldBe(3916);
        line.Message.ShouldContain("exception-HttpRequestException");
        line.Message.ShouldNotContain("secret");
        line.Message.ShouldNotContain("main.internal");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task ATimeout_IsUnclear()
    {
        _handler.Hang();
        var pending = Client(timeout: TimeSpan.FromSeconds(10)).CheckAsync(_user, Ct);
        await _handler.Started.Task;

        _time.Advance(TimeSpan.FromSeconds(11));

        (await pending).ShouldBe(RemovalCheckAnswer.Unclear);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task ATokenIssuerThatThrows_IsUnclear_AndNothingIsSent()
    {
        var tokens = new Mock<IServiceTokenIssuer>(MockBehavior.Strict);
        tokens.Setup(t => t.IssueRemovalCheckToken(_user)).Throws(new InvalidOperationException("no key"));
        var client = new MainRemovalCheckClient(_http, tokens.Object, Options.Create(ErasureTestOptions.Valid()), _time, _logger);

        (await client.CheckAsync(_user, Ct)).ShouldBe(RemovalCheckAnswer.Unclear);

        _handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task AMissingBaseAddress_IsUnclear()
    {
        using var http = new HttpClient(_handler);
        var client = new MainRemovalCheckClient(http, _tokens.Object, Options.Create(ErasureTestOptions.Valid()), _time, _logger);

        (await client.CheckAsync(_user, Ct)).ShouldBe(RemovalCheckAnswer.Unclear);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public async Task TheCallersCancellation_Propagates_ItIsNotAnAnswer()
    {
        _handler.Hang();
        using var source = new CancellationTokenSource();
        var pending = Client().CheckAsync(_user, source.Token);
        await _handler.Started.Task;

        await source.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-6/S1")]
    public async Task NoLogLine_CarriesTheTokenTheBodyOrTheUserId()
    {
        _handler.Respond(HttpStatusCode.OK, "{\"keep\":false,\"reason\":\"Secret-Reason-Text\"}");

        await Client().CheckAsync(_user, Ct);

        foreach (var record in _logger.Collector.GetSnapshot())
        {
            record.Message.ShouldNotContain("check-token-1");
            record.Message.ShouldNotContain("Secret-Reason-Text");
            record.Message.ShouldNotContain(_user.ToString());
        }
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public void Parse_IsStrict_AboutTheFourClearAnswersOnly()
    {
        MainRemovalCheckClient.Parse(Encoding.UTF8.GetBytes("{\"keep\":false,\"reason\":\"None\"}")).ShouldBe(RemovalCheckAnswer.Unused);
        MainRemovalCheckClient.Parse(Encoding.UTF8.GetBytes("{\"reason\":\"None\",\"keep\":false,\"extra\":1}")).ShouldBe(RemovalCheckAnswer.Unused);
        MainRemovalCheckClient.Parse([]).ShouldBe(RemovalCheckAnswer.Unclear);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _next = (_, _) => throw new InvalidOperationException("no response set");

        public List<RecordedRequest> Requests { get; } = [];

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Respond(HttpStatusCode status, string body, string? location = null, string mediaType = "application/json") =>
            _next = (_, _) =>
            {
                var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8) };
                response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(mediaType);
                if (location is not null)
                {
                    response.Headers.Location = new Uri(location);
                }

                return Task.FromResult(response);
            };

        public void Fail(Exception exception) => _next = (_, _) => throw exception;

        public void Hang() =>
            _next = async (_, cancellationToken) =>
            {
                Started.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw new InvalidOperationException("unreachable");
            };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new RecordedRequest(
                request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), request.Content is not null, request.Headers.Contains("Cookie")));
            return _next(request, cancellationToken);
        }
    }

    private sealed record RecordedRequest(HttpMethod Method, Uri Uri, string? Authorization, bool HasBody, bool HasCookie);
}
