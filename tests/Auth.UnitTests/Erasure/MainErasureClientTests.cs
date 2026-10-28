using System.Net;
using System.Text;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Tokens;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Erasure;

/// <summary>The typed client that calls Main's internal erase route (FEAT-010 US-2). A stub handler stands in for Main; nothing leaves the process.</summary>
public sealed class MainErasureClientTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 27, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IServiceTokenIssuer> _tokens = new(MockBehavior.Strict);
    private readonly StubHandler _handler = new();
    private readonly HttpClient _http;

    public MainErasureClientTests()
    {
        _http = new HttpClient(_handler) { BaseAddress = new Uri("https://main.test/") };
    }

    public void Dispose() => _http.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private MainErasureClient Client(TimeSpan? timeout = null)
    {
        var options = ErasureTestOptions.Valid();
        options.MainCallTimeout = timeout ?? TimeSpan.FromSeconds(10);
        return new MainErasureClient(_http, _tokens.Object, Options.Create(options), _time);
    }

    private void TokenIs(string token) => _tokens.Setup(t => t.IssueErasureToken(_user)).Returns(token);

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public async Task Erase_SendsOnePostWithABearerServiceTokenForThatUserAndNoBody()
    {
        TokenIs("service-token-1");
        _handler.Respond(HttpStatusCode.OK, "{\"listingsErased\":2,\"photoFoldersPending\":1}");

        var result = await Client().EraseAsync(_user, Ct);

        result.ShouldBe(MainErasureResult.Ok(2, 1));
        var request = _handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Post);
        request.Uri.ToString().ShouldBe("https://main.test/internal/users/11111111-2222-3333-4444-555555555555/erasure");
        request.Authorization.ShouldBe("Bearer service-token-1");
        request.HasBody.ShouldBeFalse();
        _tokens.Verify(t => t.IssueErasureToken(_user), Times.Once);
    }

    [Fact]
    public async Task Erase_TheNewContactRequestsDeletedMemberOfMain_IsIgnored_AndTheResultIsTheSame()
    {
        // Main (FEAT-011, story US-4) added contactRequestsDeleted to the erasure answer; Auth reads only the two members it knows.
        // (No AC trait: the Auth traceability test only knows the Auth features.)
        TokenIs("service-token-1");
        _handler.Respond(HttpStatusCode.OK, "{\"listingsErased\":2,\"photoFoldersPending\":1,\"contactRequestsDeleted\":5}");

        var result = await Client().EraseAsync(_user, Ct);

        result.ShouldBe(MainErasureResult.Ok(2, 1));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public async Task Erase_EveryCallMintsItsOwnFreshToken()
    {
        _tokens.SetupSequence(t => t.IssueErasureToken(_user)).Returns("t1").Returns("t2");
        _handler.Respond(HttpStatusCode.OK, "{}");
        var client = Client();

        await client.EraseAsync(_user, Ct);
        await client.EraseAsync(_user, Ct);

        _handler.Requests.Select(request => request.Authorization).ShouldBe(["Bearer t1", "Bearer t2"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Erase_Ok_WithAnUnreadableBody_IsStillAConfirmation(string body)
    {
        TokenIs("t");
        _handler.Respond(HttpStatusCode.OK, body);

        var result = await Client().EraseAsync(_user, Ct);

        result.ShouldBe(MainErasureResult.Ok(0, 0));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public async Task Erase_TokenRefused_IsRefused(HttpStatusCode status)
    {
        TokenIs("t");
        _handler.Respond(status, "{\"detail\":\"secret detail that must not matter\"}");

        var result = await Client().EraseAsync(_user, Ct);

        result.ShouldBe(MainErasureResult.Failed(DeliveryFailureKind.Refused));
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(HttpStatusCode.BadRequest)]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Erase_AnyOtherStatus_IsAnHttpStatusFailure_AndARedirectIsNotFollowed(HttpStatusCode status)
    {
        TokenIs("t");
        _handler.Respond(status, "{}", location: "https://evil.test/steal");

        var result = await Client().EraseAsync(_user, Ct);

        result.ShouldBe(MainErasureResult.Failed(DeliveryFailureKind.HttpStatus));
        _handler.Requests.ShouldHaveSingleItem("nothing is requested a second time");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Erase_ConnectionProblem_IsUnreachable()
    {
        TokenIs("t");
        _handler.Fail(new HttpRequestException("connection refused main.internal"));

        var result = await Client().EraseAsync(_user, Ct);

        result.ShouldBe(MainErasureResult.Failed(DeliveryFailureKind.Unreachable));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Erase_MainDoesNotAnswerInTime_IsATimeout()
    {
        TokenIs("t");
        _handler.Hang();
        var call = Client(TimeSpan.FromSeconds(10)).EraseAsync(_user, Ct);
        await _handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);

        _time.Advance(TimeSpan.FromSeconds(9));
        call.IsCompleted.ShouldBeFalse();
        _time.Advance(TimeSpan.FromSeconds(2));

        (await call).ShouldBe(MainErasureResult.Failed(DeliveryFailureKind.Timeout));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Erase_CallerCancels_TheCancellationIsNotSwallowed()
    {
        TokenIs("t");
        _handler.Hang();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var call = Client().EraseAsync(_user, cts.Token);
        await _handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);

        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => call);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Handler_FollowsNoRedirectAndKeepsNoCookie()
    {
        var handler = ErasureServiceCollectionExtensions.CreateMainHandler();

        handler.AllowAutoRedirect.ShouldBeFalse();
        handler.UseCookies.ShouldBeFalse();
        handler.Dispose();
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Registration_ConfiguresTheBaseAddressWithATrailingSlash_AndA16KbResponseCap()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IOptions<ErasureOptions>>(Options.Create(ErasureTestOptions.Valid()));
        services.AddSingleton(_tokens.Object);
        services.AddSingleton<TimeProvider>(_time);
        services.AddAuthErasure();
        using var provider = services.BuildServiceProvider();

        var client = provider.GetRequiredService<IMainErasureClient>().ShouldBeOfType<MainErasureClient>();
        var http = provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IMainErasureClient));

        client.ShouldNotBeNull();
        http.BaseAddress.ShouldBe(new Uri("https://main.test/"));
        http.MaxResponseContentBufferSize.ShouldBe(16 * 1024);
        MainErasureClient.MaxResponseBytes.ShouldBe(16 * 1024);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _next = (_, _) => throw new InvalidOperationException("no response set");

        public List<RecordedRequest> Requests { get; } = [];

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Respond(HttpStatusCode status, string body, string? location = null) =>
            _next = (_, _) =>
            {
                var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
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
            Requests.Add(new RecordedRequest(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), request.Content is not null));
            return _next(request, cancellationToken);
        }
    }

    private sealed record RecordedRequest(HttpMethod Method, Uri Uri, string? Authorization, bool HasBody);
}
