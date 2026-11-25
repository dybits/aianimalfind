using System.Net;
using Main.Infrastructure.Auth;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Moq;

namespace Main.UnitTests.Hosting;

/// <summary>
/// The only code that talks to Auth for signing keys (ADR-0012 section 1): it fetches one configured address, over https, with a
/// time limit and a size limit, and turns every failure into one exception with a fixed message.
/// </summary>
public sealed class AuthJwksRetrievalTests : IDisposable
{
    private const string BaseUrl = "https://localhost:7101/";
    private const string JwksAddress = "https://localhost:7101/.well-known/jwks.json";

    private readonly TestTokens _tokens = new();

    public void Dispose() => _tokens.Dispose();

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public Uri? LastUri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastUri = request.RequestUri;
            return await respond(request, cancellationToken);
        }
    }

    private static (AuthJwksDocumentRetriever Retriever, StubHandler Handler) Create(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond,
        string? baseUrl = BaseUrl,
        TimeSpan? timeout = null)
    {
        var handler = new StubHandler(respond);
        var client = new HttpClient(handler);
        AuthJwksDocumentRetriever.Configure(client);
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(AuthJwksDocumentRetriever.ClientName)).Returns(client);
        var options = Options.Create(new AuthApiOptions { BaseUrl = baseUrl });
        return (new AuthJwksDocumentRetriever(factory.Object, options, timeout ?? TimeSpan.FromSeconds(5)), handler);
    }

    private static Task<HttpResponseMessage> Ok(string body) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task GetDocument_FetchesOnlyTheConfiguredJwksAddress()
    {
        var (retriever, handler) = Create((_, _) => Ok("{\"keys\":[]}"));

        var document = await retriever.GetDocumentAsync(JwksAddress, TestContext.Current.CancellationToken);

        document.ShouldBe("{\"keys\":[]}");
        handler.Calls.ShouldBe(1);
        handler.LastUri.ShouldBe(new Uri(JwksAddress));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S8")]
    [InlineData("https://evil.example/.well-known/jwks.json")]
    [InlineData("http://localhost:7101/.well-known/jwks.json")]
    [InlineData("https://localhost:7101/.well-known/other.json")]
    [InlineData("https://localhost:7101/.well-known/jwks.json?x=1")]
    [InlineData("not a uri")]
    public async Task GetDocument_AnyOtherAddress_IsRefusedWithoutACall(string address)
    {
        var (retriever, handler) = Create((_, _) => Ok("{}"));

        var failure = await Should.ThrowAsync<AuthKeysUnavailableException>(() => retriever.GetDocumentAsync(address, TestContext.Current.CancellationToken));

        handler.Calls.ShouldBe(0);
        failure.Message.ShouldNotContain("evil");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task GetDocument_ABaseAddressWithoutHttps_IsRefusedWithoutACall()
    {
        var (retriever, handler) = Create((_, _) => Ok("{}"), baseUrl: "http://localhost:7101/");

        await Should.ThrowAsync<AuthKeysUnavailableException>(() => retriever.GetDocumentAsync("http://localhost:7101/.well-known/jwks.json", TestContext.Current.CancellationToken));

        handler.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task GetDocument_NoBaseAddressConfigured_IsUnavailable()
    {
        var (retriever, _) = Create((_, _) => Ok("{}"), baseUrl: null);

        await Should.ThrowAsync<AuthKeysUnavailableException>(() => retriever.GetDocumentAsync(JwksAddress, TestContext.Current.CancellationToken));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S8")]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.NoContent)]
    public async Task GetDocument_AnyStatusButOk_IsUnavailableAndARedirectIsNeverFollowed(HttpStatusCode status)
    {
        var (retriever, handler) = Create((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Headers = { Location = new Uri("https://evil.example/keys") },
        }));

        await Should.ThrowAsync<AuthKeysUnavailableException>(() => retriever.GetDocumentAsync(JwksAddress, TestContext.Current.CancellationToken));

        handler.Calls.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task GetDocument_ADocumentOverSixtyFourKilobytes_IsUnavailable()
    {
        var (retriever, _) = Create((_, _) => Ok(new string('x', 70 * 1024)));

        await Should.ThrowAsync<AuthKeysUnavailableException>(() => retriever.GetDocumentAsync(JwksAddress, TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task GetDocument_ConnectionFailure_IsUnavailableWithAFixedMessage()
    {
        var (retriever, _) = Create((_, _) => throw new HttpRequestException("connection refused: 10.1.2.3"));

        var failure = await Should.ThrowAsync<AuthKeysUnavailableException>(() => retriever.GetDocumentAsync(JwksAddress, TestContext.Current.CancellationToken));

        failure.Message.ShouldBe("The Auth service could not be reached.");
        failure.Message.ShouldNotContain("10.1.2.3");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task GetDocument_NoAnswerInTime_IsUnavailable()
    {
        var (retriever, _) = Create(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }, timeout: TimeSpan.FromMilliseconds(50));

        var failure = await Should.ThrowAsync<AuthKeysUnavailableException>(() => retriever.GetDocumentAsync(JwksAddress, TestContext.Current.CancellationToken));

        failure.Message.ShouldBe("The Auth service did not answer in time.");
    }

    [Fact]
    public async Task GetDocument_CancelledByTheCaller_IsNotAKeyOutage()
    {
        using var cancellation = new CancellationTokenSource();
        var (retriever, _) = Create(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var pending = retriever.GetDocumentAsync(JwksAddress, cancellation.Token);
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public void Configure_NoOverallTimeoutAndASixtyFourKilobyteBuffer()
    {
        using var client = new HttpClient();

        AuthJwksDocumentRetriever.Configure(client);

        client.Timeout.ShouldBe(Timeout.InfiniteTimeSpan);
        client.MaxResponseContentBufferSize.ShouldBe(64 * 1024);
        AuthJwksDocumentRetriever.FetchTimeout.ShouldBe(TimeSpan.FromSeconds(30));
        Should.Throw<ArgumentNullException>(() => AuthJwksDocumentRetriever.Configure(null!));
    }

    [Fact]
    public void JwksUri_IsTheWellKnownPathBelowTheBaseAddress()
    {
        AuthJwksDocumentRetriever.JwksUri(BaseUrl).ToString().ShouldBe(JwksAddress);
        AuthJwksDocumentRetriever.JwksUri("https://auth.example/").ToString().ShouldBe("https://auth.example/.well-known/jwks.json");
        Should.Throw<ArgumentException>(() => AuthJwksDocumentRetriever.JwksUri(" "));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task Retriever_BuildsAConfigurationWithTheKeysThatHaveAnId()
    {
        var documents = new Mock<IDocumentRetriever>();
        documents.Setup(d => d.GetDocumentAsync(JwksAddress, It.IsAny<CancellationToken>())).ReturnsAsync(_tokens.JwksJson(includeKeyWithoutId: true));

        var configuration = await new AuthJwksRetriever().GetConfigurationAsync(JwksAddress, documents.Object, TestContext.Current.CancellationToken);

        configuration.SigningKeys.ShouldHaveSingleItem().KeyId.ShouldBe(TestTokens.KeyId);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S8")]
    [InlineData("{\"keys\":[]}")]
    [InlineData("not json at all")]
    [InlineData("")]
    public async Task Retriever_NoUsableKeyOrNotAKeySet_IsUnavailable(string document)
    {
        var documents = new Mock<IDocumentRetriever>();
        documents.Setup(d => d.GetDocumentAsync(JwksAddress, It.IsAny<CancellationToken>())).ReturnsAsync(document);

        await Should.ThrowAsync<AuthKeysUnavailableException>(() =>
            new AuthJwksRetriever().GetConfigurationAsync(JwksAddress, documents.Object, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Retriever_AFailingDocumentSource_PassesTheOutageOn()
    {
        var documents = new Mock<IDocumentRetriever>();
        documents.Setup(d => d.GetDocumentAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new AuthKeysUnavailableException());

        await Should.ThrowAsync<AuthKeysUnavailableException>(() =>
            new AuthJwksRetriever().GetConfigurationAsync(JwksAddress, documents.Object, TestContext.Current.CancellationToken));
        await Should.ThrowAsync<ArgumentNullException>(() => new AuthJwksRetriever().GetConfigurationAsync(JwksAddress, null!, TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task ConfigurationManager_FetchesKeysOnlyWhenFirstAsked_AndKeepsThemCached()
    {
        var (retriever, handler) = Create((_, _) => Ok(_tokens.JwksJson()));
        var manager = Main.Api.Hosting.AuthenticationSetup.CreateConfigurationManager(BaseUrl, new AuthJwksRetriever(), retriever);
        handler.Calls.ShouldBe(0);

        var first = await manager.GetConfigurationAsync(TestContext.Current.CancellationToken);
        var second = await manager.GetConfigurationAsync(TestContext.Current.CancellationToken);

        first.SigningKeys.ShouldHaveSingleItem().KeyId.ShouldBe(TestTokens.KeyId);
        second.ShouldBeSameAs(first);
        handler.Calls.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public async Task ConfigurationManager_AnOutageBeforeTheFirstFetch_SurfacesTheKeysExceptionForTheChallenge()
    {
        var (retriever, _) = Create((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var manager = Main.Api.Hosting.AuthenticationSetup.CreateConfigurationManager(BaseUrl, new AuthJwksRetriever(), retriever);

        var failure = await Should.ThrowAsync<InvalidOperationException>(() => manager.GetConfigurationAsync(TestContext.Current.CancellationToken));

        Main.Api.Hosting.KeysUnavailableChallenge.IsKeysUnavailable(failure).ShouldBeTrue();
    }
}
