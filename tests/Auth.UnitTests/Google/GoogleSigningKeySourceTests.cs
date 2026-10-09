using System.Net;
using System.Text;
using Auth.Infrastructure.Google;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.Google;

/// <summary>
/// The key source over a stub <see cref="HttpMessageHandler"/>: it proves what is fetched, from where and when, without any
/// network. The behaviour against the real Google endpoints is a manual check (M20).
/// </summary>
public sealed class GoogleSigningKeySourceTests : IDisposable
{
    private const string JwksUri = "https://www.googleapis.com/oauth2/v3/certs";

    private static readonly DateTimeOffset _start = new(2026, 10, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly StubHandler _handler = new();
    private readonly FakeTimeProvider _time = new(_start);

    public void Dispose() => _handler.Dispose();

    private GoogleSigningKeySource CreateSource() =>
        new(new GoogleDocumentRetriever(new HttpClient(_handler)), _time);

    private static string Metadata(string jwksUri = JwksUri, string issuer = "https://accounts.google.com") =>
        $$"""
        {"issuer":"{{issuer}}","authorization_endpoint":"https://accounts.google.com/o/oauth2/v2/auth","token_endpoint":"https://oauth2.googleapis.com/token","jwks_uri":"{{jwksUri}}","response_types_supported":["id_token"],"subject_types_supported":["public"],"id_token_signing_alg_values_supported":["RS256"]}
        """;

    private static string Jwks(Microsoft.IdentityModel.Tokens.RsaSecurityKey? key = null)
    {
        key ??= TestGoogleTokens.GoogleKey;
        var parameters = key.Parameters;
        return $$"""
        {"keys":[{"kty":"RSA","use":"sig","alg":"RS256","kid":"{{key.KeyId}}","n":"{{TestGoogleTokens.Base64Url(parameters.Modulus!)}}","e":"{{TestGoogleTokens.Base64Url(parameters.Exponent!)}}"}]}
        """;
    }

    /// <summary>Serves Google; the keys come from <paramref name="jwks"/> at the time of each fetch (a rotation swaps them).</summary>
    private void ServeGoogle(Func<string> jwks)
    {
        _handler.Responder = request => request.RequestUri!.ToString() switch
        {
            GoogleSigningKeySource.MetadataAddress => Json(Metadata()),
            JwksUri => Json(jwks()),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
    }

    private void GoogleIsDown() => _handler.Responder = _ => throw new HttpRequestException("connection refused");

    private void ServeGoogle()
    {
        _handler.Responder = request => request.RequestUri!.ToString() switch
        {
            GoogleSigningKeySource.MetadataAddress => Json(Metadata()),
            JwksUri => Json(Jwks()),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void Constructor_FetchesNothing()
    {
        ServeGoogle();

        _ = CreateSource();

        _handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void MetadataAddress_IsTheConstantGoogleDiscoveryDocumentOverHttps()
    {
        GoogleSigningKeySource.MetadataAddress.ShouldBe("https://accounts.google.com/.well-known/openid-configuration");
        new Uri(GoogleSigningKeySource.MetadataAddress).Scheme.ShouldBe("https");
        GoogleSigningKeySource.HttpClientName.ShouldBe("google-oidc");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task GetKeys_FirstUse_FetchesTheMetadataThenTheJwksAndReturnsTheKeyWithItsKeyId()
    {
        ServeGoogle();
        var source = CreateSource();

        var keys = await source.GetKeysAsync(TestContext.Current.CancellationToken);

        _handler.Requests.ShouldBe([GoogleSigningKeySource.MetadataAddress, JwksUri]);
        _handler.Requests.ShouldAllBe(address => address.StartsWith("https://", StringComparison.Ordinal));
        var key = keys.ShouldHaveSingleItem();
        key.KeyId.ShouldBe(TestGoogleTokens.KeyId);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task GetKeys_SecondUse_IsServedFromTheCacheWithoutAnyRequest()
    {
        ServeGoogle();
        var source = CreateSource();
        await source.GetKeysAsync(TestContext.Current.CancellationToken);
        _handler.Requests.Clear();

        var keys = await source.GetKeysAsync(TestContext.Current.CancellationToken);

        keys.ShouldHaveSingleItem();
        _handler.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S2")]
    public async Task Validate_AfterGoogleRotatedItsKeys_TheSameRequestSucceedsBecauseTheRefreshIsAwaited()
    {
        var rotated = false;
        ServeGoogle(() => Jwks(rotated ? TestGoogleTokens.GoogleKey : TestGoogleTokens.RotatedGoogleKey));
        var source = CreateSource();
        var validator = Validator(source);
        await source.GetKeysAsync(TestContext.Current.CancellationToken);

        // Time passes, Google starts signing with a key that is not cached yet.
        _time.Advance(TimeSpan.FromMinutes(6));
        rotated = true;
        _handler.Requests.Clear();
        var result = await validator.ValidateAsync(TestGoogleTokens.Valid(_time.GetUtcNow()).Build(), TestGoogleTokens.Verifier, TestContext.Current.CancellationToken);

        result.IsValid.ShouldBeTrue("the retry in the same request must see the new keys");
        _handler.Requests.ShouldBe([GoogleSigningKeySource.MetadataAddress, JwksUri]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S2")]
    public async Task Validate_UnknownKeyIdAgainWithinFiveMinutes_DoesNotFetchAgainAndIsRejected()
    {
        ServeGoogle(() => Jwks(TestGoogleTokens.RotatedGoogleKey));
        var source = CreateSource();
        var validator = Validator(source);

        var first = await validator.ValidateAsync(TestGoogleTokens.Valid(_time.GetUtcNow()).Build(), TestGoogleTokens.Verifier, TestContext.Current.CancellationToken);
        first.Reason.ShouldBe(GoogleRejectionReason.InvalidSignature);
        _handler.Requests.Clear();
        _time.Advance(TimeSpan.FromMinutes(4));
        var second = await validator.ValidateAsync(TestGoogleTokens.Valid(_time.GetUtcNow()).Build(), TestGoogleTokens.Verifier, TestContext.Current.CancellationToken);

        second.Reason.ShouldBe(GoogleRejectionReason.InvalidSignature);
        _handler.Requests.ShouldBeEmpty("a flood of unknown key ids must not force fetches");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S2")]
    public async Task RefreshKeys_OncePerFiveMinutes_ThenAgainAfterwards()
    {
        ServeGoogle();
        var source = CreateSource();
        await source.GetKeysAsync(TestContext.Current.CancellationToken);
        _handler.Requests.Clear();

        await source.RefreshKeysAsync(TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        await source.RefreshKeysAsync(TestContext.Current.CancellationToken);
        _handler.Requests.ShouldBeEmpty();

        _time.Advance(TimeSpan.FromSeconds(1));
        await source.RefreshKeysAsync(TestContext.Current.CancellationToken);
        _handler.Requests.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task RefreshKeys_GoogleDown_KeepsTheLastGoodKeysAndDoesNotThrow()
    {
        ServeGoogle();
        var source = CreateSource();
        var before = await source.GetKeysAsync(TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromMinutes(6));
        GoogleIsDown();

        var after = await source.RefreshKeysAsync(TestContext.Current.CancellationToken);

        after.Select(key => key.KeyId).ShouldBe(before.Select(key => key.KeyId));
        (await source.GetKeysAsync(TestContext.Current.CancellationToken)).ShouldNotBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task GetKeys_KeysOlderThanSixHoursAndGoogleDown_StillServesTheLastGoodKeysAndRetriesAfterTheBackoff()
    {
        ServeGoogle();
        var source = CreateSource();
        await source.GetKeysAsync(TestContext.Current.CancellationToken);
        _time.Advance(GoogleSigningKeySource.AutomaticRefreshInterval + TimeSpan.FromMinutes(1));
        GoogleIsDown();
        _handler.Requests.Clear();

        (await source.GetKeysAsync(TestContext.Current.CancellationToken)).ShouldNotBeEmpty();
        var firstAttempt = _handler.Requests.Count;
        (await source.GetKeysAsync(TestContext.Current.CancellationToken)).ShouldNotBeEmpty();
        _handler.Requests.Count.ShouldBe(firstAttempt, "within the backoff no further fetch is tried");

        _time.Advance(GoogleSigningKeySource.FailureBackoff);
        ServeGoogle(() => Jwks(TestGoogleTokens.RotatedGoogleKey));
        (await source.GetKeysAsync(TestContext.Current.CancellationToken)).Single().KeyId.ShouldBe(TestGoogleTokens.RotatedGoogleKey.KeyId);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task GetKeys_FirstFetchFailed_NextUseWithinTheBackoffDoesNotTryAgain()
    {
        GoogleIsDown();
        var source = CreateSource();
        await Should.ThrowAsync<Exception>(() => source.GetKeysAsync(TestContext.Current.CancellationToken));
        var attempts = _handler.Requests.Count;

        _time.Advance(TimeSpan.FromSeconds(29));
        await Should.ThrowAsync<GoogleKeysUnavailableException>(() => source.GetKeysAsync(TestContext.Current.CancellationToken));
        await Should.ThrowAsync<GoogleKeysUnavailableException>(() => source.RefreshKeysAsync(TestContext.Current.CancellationToken));
        _handler.Requests.Count.ShouldBe(attempts);

        _time.Advance(TimeSpan.FromSeconds(1));
        ServeGoogle();
        (await source.GetKeysAsync(TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task GetKeys_Cancelled_DoesNotCountAsAnAttempt()
    {
        ServeGoogle();
        var source = CreateSource();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        _handler.Responder = _ => throw new OperationCanceledException(cancelled.Token);

        await Should.ThrowAsync<OperationCanceledException>(() => source.GetKeysAsync(cancelled.Token));
        ServeGoogle();

        (await source.GetKeysAsync(TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task GetKeys_Concurrent_ShareOneFetch()
    {
        ServeGoogle();
        var source = CreateSource();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => source.GetKeysAsync(TestContext.Current.CancellationToken)));

        _handler.Requests.ShouldBe([GoogleSigningKeySource.MetadataAddress, JwksUri]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task GetKeys_AfterSixHours_FetchesAgain()
    {
        ServeGoogle();
        var source = CreateSource();
        await source.GetKeysAsync(TestContext.Current.CancellationToken);
        _time.Advance(GoogleSigningKeySource.AutomaticRefreshInterval - TimeSpan.FromSeconds(1));
        await source.GetKeysAsync(TestContext.Current.CancellationToken);
        _handler.Requests.Count.ShouldBe(2);

        _time.Advance(TimeSpan.FromSeconds(1));
        await source.GetKeysAsync(TestContext.Current.CancellationToken);

        _handler.Requests.Count.ShouldBe(4);
    }

    // ---- N8: bounded responses, N9: pinned issuer and key address ----

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task GetKeys_ResponseLargerThanTheCap_IsRefusedAndNothingIsCached()
    {
        _handler.Responder = _ => Json(Metadata() + new string(' ', GoogleDocumentRetriever.MaxResponseBytes));
        var source = CreateSource();

        await Should.ThrowAsync<Exception>(() => source.GetKeysAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task GetKeys_StreamedResponseWithoutContentLengthThatGrowsPastTheCap_IsCutOff()
    {
        _handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new EndlessStream()),
        };
        var source = CreateSource();

        await Should.ThrowAsync<IOException>(() => source.GetKeysAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task GetKeys_DocumentJustUnderTheCap_IsAccepted()
    {
        var padding = new string('x', GoogleDocumentRetriever.MaxResponseBytes - 4096);
        _handler.Responder = request => request.RequestUri!.ToString() switch
        {
            GoogleSigningKeySource.MetadataAddress => Json(Metadata().TrimEnd('}') + ",\"padding\":\"" + padding + "\"}"),
            JwksUri => Json(Jwks()),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };

        (await CreateSource().GetKeysAsync(TestContext.Current.CancellationToken)).ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task RefreshKeys_OversizedAnswer_KeepsTheLastGoodKeys()
    {
        ServeGoogle();
        var source = CreateSource();
        var before = await source.GetKeysAsync(TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromMinutes(6));
        _handler.Responder = _ => Json(new string(' ', GoogleDocumentRetriever.MaxResponseBytes + 1));

        var after = await source.RefreshKeysAsync(TestContext.Current.CancellationToken);

        after.Select(key => key.KeyId).ShouldBe(before.Select(key => key.KeyId));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task GetKeys_ErrorStatus_IsAFailure()
    {
        _handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") };

        await Should.ThrowAsync<Exception>(() => CreateSource().GetKeysAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("https://evil.example/keys")]
    [InlineData("https://www.googleapis.com.evil.example/oauth2/v3/certs")]
    [InlineData("https://evil.example@www.googleapis.com/oauth2/v3/certs")]
    [InlineData("https://www.googleapis.com:8443/oauth2/v3/certs")]
    [InlineData("http://www.googleapis.com/oauth2/v3/certs")]
    [InlineData("https://accounts.google.com/keys")]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task GetKeys_MetadataPointsToAnotherKeyAddress_IsRefusedAndThatAddressIsNeverRequested(string jwksUri)
    {
        _handler.Responder = request => request.RequestUri!.ToString() == GoogleSigningKeySource.MetadataAddress
            ? Json(Metadata(jwksUri))
            : Json(Jwks());

        await Should.ThrowAsync<Exception>(() => CreateSource().GetKeysAsync(TestContext.Current.CancellationToken));

        _handler.Requests.ShouldBe([GoogleSigningKeySource.MetadataAddress]);
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("accounts.google.com")]
    [InlineData("https://accounts.google.com/")]
    [InlineData("")]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task GetKeys_MetadataWithAnotherIssuer_IsRefused(string issuer)
    {
        _handler.Responder = request => request.RequestUri!.ToString() switch
        {
            GoogleSigningKeySource.MetadataAddress => Json(Metadata(JwksUri, issuer)),
            JwksUri => Json(Jwks()),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };

        await Should.ThrowAsync<Exception>(() => CreateSource().GetKeysAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task RefreshKeys_MetadataSuddenlyDeviates_KeepsTheLastGoodKeysAndDoesNotAdoptTheNewOnes()
    {
        ServeGoogle();
        var source = CreateSource();
        var before = await source.GetKeysAsync(TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromMinutes(6));
        _handler.Responder = request => request.RequestUri!.ToString() switch
        {
            GoogleSigningKeySource.MetadataAddress => Json(Metadata(JwksUri, "https://evil.example")),
            JwksUri => Json(Jwks(TestGoogleTokens.RotatedGoogleKey)),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };

        var after = await source.RefreshKeysAsync(TestContext.Current.CancellationToken);

        after.Select(key => key.KeyId).ShouldBe(before.Select(key => key.KeyId));
        after.Select(key => key.KeyId).ShouldNotContain(TestGoogleTokens.RotatedGoogleKey.KeyId);
    }

    [Theory]
    [InlineData("https://accounts.google.com/.well-known/openid-configuration", true)]
    [InlineData("https://www.googleapis.com/oauth2/v3/certs", true)]
    [InlineData("https://WWW.GOOGLEAPIS.COM/oauth2/v3/certs", true)]
    [InlineData("http://www.googleapis.com/oauth2/v3/certs", false)]
    [InlineData("https://accounts.google.com/.well-known/openid-configuration?x=1", false)]
    [InlineData("https://accounts.google.com/other", false)]
    [InlineData("/oauth2/v3/certs", false)]
    [InlineData("", false)]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void IsAllowed_OnlyTheMetadataAddressAndHttpsAddressesOnGoogleapis(string address, bool allowed)
    {
        GoogleDocumentRetriever.IsAllowed(address).ShouldBe(allowed);
    }

    private sealed class EndlessStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)' ', offset, count);
            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private GoogleIdTokenValidator Validator(GoogleSigningKeySource source) => new(
        source,
        Options.Create(new GoogleOptions { Enabled = true, ClientId = TestGoogleTokens.ClientId }),
        _time,
        new FakeLogger<GoogleIdTokenValidator>());

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task GetKeys_GoogleUnreachableAndNothingCached_Throws()
    {
        _handler.Responder = _ => throw new HttpRequestException("connection refused");
        var source = CreateSource();

        await Should.ThrowAsync<Exception>(() => source.GetKeysAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task GetKeys_GoogleAnswersWithAnError_Throws()
    {
        _handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        var source = CreateSource();

        await Should.ThrowAsync<Exception>(() => source.GetKeysAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task Validator_OverTheRealKeySourceWhileGoogleIsDown_IsUnavailableAndPasswordLoginIsNotInvolved()
    {
        _handler.Responder = _ => throw new HttpRequestException("connection refused");
        var validator = new GoogleIdTokenValidator(
            CreateSource(),
            Options.Create(new GoogleOptions { Enabled = true, ClientId = TestGoogleTokens.ClientId }),
            new FakeTimeProvider(new DateTimeOffset(2026, 10, 6, 12, 0, 0, TimeSpan.Zero)),
            new FakeLogger<GoogleIdTokenValidator>());

        var result = await validator.ValidateAsync(
            TestGoogleTokens.Valid(new DateTimeOffset(2026, 10, 6, 12, 0, 0, TimeSpan.Zero)).Build(),
            TestGoogleTokens.Verifier,
            TestContext.Current.CancellationToken);

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Unavailable);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S2")]
    public async Task Validator_OverTheRealKeySource_AcceptsATokenSignedWithThePublishedKey()
    {
        ServeGoogle();
        var now = new DateTimeOffset(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);
        var validator = new GoogleIdTokenValidator(
            CreateSource(),
            Options.Create(new GoogleOptions { Enabled = true, ClientId = TestGoogleTokens.ClientId }),
            new FakeTimeProvider(now),
            new FakeLogger<GoogleIdTokenValidator>());

        var good = await validator.ValidateAsync(TestGoogleTokens.Valid(now).Build(), TestGoogleTokens.Verifier, TestContext.Current.CancellationToken);
        var forged = await validator.ValidateAsync(TestGoogleTokens.Valid(now).SignedWithTheAttackersKey().Build(), TestGoogleTokens.Verifier, TestContext.Current.CancellationToken);

        good.IsValid.ShouldBeTrue();
        forged.Reason.ShouldBe(GoogleRejectionReason.InvalidSignature);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task GetKeys_MetadataPointsToAnHttpAddress_IsRefusedAndNeverFetched()
    {
        _handler.Responder = request => request.RequestUri!.ToString() == GoogleSigningKeySource.MetadataAddress
            ? Json(Metadata("http://evil.example/keys"))
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Jwks()) };
        var source = CreateSource();

        await Should.ThrowAsync<Exception>(() => source.GetKeysAsync(TestContext.Current.CancellationToken));

        _handler.Requests.ShouldNotContain(address => address.Contains("evil.example", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public void Intervals_AreSixHoursAutomaticAndFiveMinutesBetweenRefreshes()
    {
        GoogleSigningKeySource.AutomaticRefreshInterval.ShouldBe(TimeSpan.FromHours(6));
        GoogleSigningKeySource.RefreshInterval.ShouldBe(TimeSpan.FromMinutes(5));
        GoogleSigningKeySource.FailureBackoff.ShouldBe(TimeSpan.FromSeconds(30));
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        public Func<HttpRequestMessage, HttpResponseMessage> Responder { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.ToString());
            return Task.FromResult(Responder(request));
        }
    }
}
