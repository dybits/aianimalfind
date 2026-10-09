using System.Net;
using System.Security.Cryptography;
using System.Text;
using Auth.Api.Features.Login;
using Auth.Infrastructure.Google;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Moq;

namespace Auth.UnitTests.Qa;

/// <summary>
/// QA iteration 1 (PR A, FEAT-003): hostile Google ID tokens that the validator matrix of the developer does not build.
/// Header injection (<c>jwk</c>, <c>jku</c>, <c>x5u</c>, <c>x5c</c>), numeric edge values of <c>exp</c>/<c>iat</c>/<c>nbf</c>,
/// claims of the wrong JSON type, time-zone independence, look-alike (homoglyph) domains. A token must always end in a
/// rejection or an acceptance; it must never throw.
/// </summary>
public sealed class GoogleHostileTokenQaTests
{
    private static readonly DateTimeOffset _now = new(2026, 10, 9, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan _skew = TimeSpan.FromMinutes(1);

    private readonly FakeTimeProvider _time = new(_now);
    private readonly FakeGoogleSigningKeySource _keys = new();
    private readonly GoogleIdTokenValidator _validator;

    public GoogleHostileTokenQaTests()
    {
        _validator = new GoogleIdTokenValidator(
            _keys,
            Options.Create(new GoogleOptions { Enabled = true, ClientId = TestGoogleTokens.ClientId, MaxTokenAge = TimeSpan.FromMinutes(5), ClockSkew = _skew }),
            _time,
            NullLogger<GoogleIdTokenValidator>.Instance);
    }

    private static GoogleTokenBuilder Token() => TestGoogleTokens.Valid(_now);

    private Task<GoogleIdTokenValidationResult> ValidateAsync(string token, string? verifier = TestGoogleTokens.Verifier) =>
        _validator.ValidateAsync(token, verifier, TestContext.Current.CancellationToken);

    private async Task AssertRejectedAsync(string token)
    {
        var result = await ValidateAsync(token);
        result.IsValid.ShouldBeFalse();
        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Invalid);
        result.Subject.ShouldBeNull();
        result.NonceHash.ShouldBeNull();
    }

    /// <summary>Signs a hand-written header and payload with RS256 and the given key (compact JWS).</summary>
    private static string Sign(string headerJson, string payloadJson, RSA key)
    {
        var signingInput = TestGoogleTokens.Base64Url(Encoding.UTF8.GetBytes(headerJson)) + "." + TestGoogleTokens.Base64Url(Encoding.UTF8.GetBytes(payloadJson));
        var signature = key.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return signingInput + "." + TestGoogleTokens.Base64Url(signature);
    }

    private static string Payload(string overrides = "")
    {
        var iat = _now.ToUnixTimeSeconds();
        var nonce = TestGoogleTokens.NonceFor(TestGoogleTokens.Verifier);
        var baseClaims = new Dictionary<string, string>
        {
            ["iss"] = "\"https://accounts.google.com\"",
            ["aud"] = $"\"{TestGoogleTokens.ClientId}\"",
            ["sub"] = $"\"{TestGoogleTokens.Subject}\"",
            ["email"] = $"\"{TestGoogleTokens.Email}\"",
            ["email_verified"] = "true",
            ["nonce"] = $"\"{nonce}\"",
            ["iat"] = iat.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["exp"] = (iat + 3600).ToString(System.Globalization.CultureInfo.InvariantCulture),
        };

        // overrides: "name=json-value;name=json-value"
        foreach (var pair in overrides.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var index = pair.IndexOf('=', StringComparison.Ordinal);
            var name = pair[..index];
            var value = pair[(index + 1)..];
            if (value == "<remove>")
            {
                baseClaims.Remove(name);
            }
            else
            {
                baseClaims[name] = value;
            }
        }

        return "{" + string.Join(',', baseClaims.Select(pair => $"\"{pair.Key}\":{pair.Value}")) + "}";
    }

    private static string GoogleHeader(string extra = "") =>
        $$"""{"alg":"RS256","typ":"JWT","kid":"{{TestGoogleTokens.KeyId}}"{{extra}}}""";

    private static string AttackerPublicJwk()
    {
        var parameters = TestGoogleTokens.AttackerSigningKey.Rsa!.ExportParameters(includePrivateParameters: false);
        return $$"""{"kty":"RSA","kid":"{{TestGoogleTokens.KeyId}}","n":"{{TestGoogleTokens.Base64Url(parameters.Modulus!)}}","e":"{{TestGoogleTokens.Base64Url(parameters.Exponent!)}}"}""";
    }

    // ---- sanity: the hand-written helper builds a token the validator accepts, so the rejections below are about the defect ----

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task HandWrittenToken_SignedWithTheGoogleKey_IsAcceptedSoTheNegativeCasesProveTheirDefect()
    {
        var token = Sign(GoogleHeader(), Payload(), TestGoogleTokens.GoogleSigningKey.Rsa!);

        (await ValidateAsync(token)).IsValid.ShouldBeTrue();
    }

    // ---- header injection: the key must come from Google's set, never from the token ----

    [Theory]
    [InlineData("jwk")]
    [InlineData("jku")]
    [InlineData("x5u")]
    [InlineData("x5c")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task EmbeddedKeyHeader_SignedByTheAttacker_IsRejectedBecauseKeysComeOnlyFromGoogle(string header)
    {
        var extra = header switch
        {
            "jwk" => $",\"jwk\":{AttackerPublicJwk()}",
            "jku" => ",\"jku\":\"https://evil.example/keys.json\"",
            "x5u" => ",\"x5u\":\"https://evil.example/cert.pem\"",
            _ => $",\"x5c\":[\"{Convert.ToBase64String(TestGoogleTokens.AttackerSigningKey.Rsa!.ExportSubjectPublicKeyInfo())}\"]",
        };
        var token = Sign(GoogleHeader(extra), Payload(), TestGoogleTokens.AttackerSigningKey.Rsa!);

        var result = await ValidateAsync(token);

        result.IsValid.ShouldBeFalse();
        result.Reason.ShouldBe(GoogleRejectionReason.InvalidSignature);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task EmbeddedJwkWithAnUnknownKeyId_IsRejectedAndOnlyOneKeyRefreshIsRequested()
    {
        var header = $$"""{"alg":"RS256","typ":"JWT","kid":"attacker-chosen","jwk":{{AttackerPublicJwk()}}}""";
        var token = Sign(header, Payload(), TestGoogleTokens.AttackerSigningKey.Rsa!);

        (await ValidateAsync(token)).Reason.ShouldBe(GoogleRejectionReason.InvalidSignature);
        _keys.RefreshRequests.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task CriticalHeaderWithAnUnknownExtension_OnATokenSignedByTheAttacker_IsRejected()
    {
        var token = Sign(GoogleHeader(",\"crit\":[\"exp-x\"],\"exp-x\":1"), Payload(), TestGoogleTokens.AttackerSigningKey.Rsa!);

        await AssertRejectedAsync(token);
    }

    // ---- exp / iat / nbf numeric edges ----

    [Theory]
    [InlineData("exp=9223372036854775807")]
    [InlineData("exp=-1")]
    [InlineData("exp=0")]
    [InlineData("exp=\"abc\"")]
    [InlineData("exp=null")]
    [InlineData("exp=[1]")]
    [InlineData("exp={}")]
    [InlineData("exp=1e400")]
    [InlineData("exp=<remove>")]
    [InlineData("iat=9223372036854775807")]
    [InlineData("iat=-9223372036854775808")]
    [InlineData("iat=0")]
    [InlineData("iat=-1")]
    [InlineData("iat=\"abc\"")]
    [InlineData("iat=null")]
    [InlineData("iat=[]")]
    [InlineData("iat=<remove>")]
    [InlineData("nbf=9223372036854775807")]
    [InlineData("nbf=\"abc\"")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task NumericOrTypeEdgesOfTheTimeClaims_AreRejectedNeverThrown(string overrides)
    {
        var token = Sign(GoogleHeader(), Payload(overrides), TestGoogleTokens.GoogleSigningKey.Rsa!);

        await AssertRejectedAsync(token);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task IssuedAtAsAFractionalNumber_IsRejectedOrAcceptedButNeverThrows()
    {
        var iat = _now.ToUnixTimeSeconds();
        var token = Sign(GoogleHeader(), Payload($"iat={iat}.5"), TestGoogleTokens.GoogleSigningKey.Rsa!);

        var result = await Record.ExceptionAsync(() => ValidateAsync(token));

        result.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task NotBefore_InTheFutureBeyondTheSkew_IsNotYetValidAndWithinTheSkewIsAccepted()
    {
        var beyond = _now.AddMinutes(1).AddSeconds(1).ToUnixTimeSeconds();
        var within = _now.AddMinutes(1).ToUnixTimeSeconds();

        var rejected = await ValidateAsync(Sign(GoogleHeader(), Payload($"nbf={beyond}"), TestGoogleTokens.GoogleSigningKey.Rsa!));
        var accepted = await ValidateAsync(Sign(GoogleHeader(), Payload($"nbf={within}"), TestGoogleTokens.GoogleSigningKey.Rsa!));

        rejected.Reason.ShouldBe(GoogleRejectionReason.NotYetValid);
        accepted.IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Expiry_ExactlyAtTheSkewLimit_IsAcceptedAndOneSecondLaterIsExpired()
    {
        var atLimit = Token().IssuedAt(_now.AddMinutes(-2)).ExpiresAt(_now.AddMinutes(-1)).Build();
        var pastLimit = Token().IssuedAt(_now.AddMinutes(-2)).ExpiresAt(_now.AddMinutes(-1).AddSeconds(-1)).Build();

        (await ValidateAsync(atLimit)).IsValid.ShouldBeTrue();
        var result = await ValidateAsync(pastLimit);
        result.Reason.ShouldBe(GoogleRejectionReason.Expired);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TokenWithAnExpiryBeforeItsIssueTime_IsRejected()
    {
        var token = Token().IssuedAt(_now).ExpiresAt(_now.AddMinutes(-10)).Build();

        await AssertRejectedAsync(token);
    }

    // ---- claims of the wrong JSON type ----

    [Theory]
    [InlineData("nonce=12345")]
    [InlineData("nonce=[\"a\"]")]
    [InlineData("nonce={}")]
    [InlineData("nonce=true")]
    [InlineData("nonce=null")]
    [InlineData("email=12345")]
    [InlineData("email={}")]
    [InlineData("email=null")]
    [InlineData("sub={}")]
    [InlineData("sub=[\"1\"]")]
    [InlineData("sub=null")]
    [InlineData("iss=[\"https://accounts.google.com\",\"https://evil.example\"]")]
    [InlineData("iss=123")]
    [InlineData("aud=123")]
    [InlineData("aud=[]")]
    [InlineData("aud={}")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task ClaimsOfTheWrongJsonType_AreRejectedNeverThrown(string overrides)
    {
        var token = Sign(GoogleHeader(), Payload(overrides), TestGoogleTokens.GoogleSigningKey.Rsa!);

        await AssertRejectedAsync(token);
    }

    [Theory]
    [InlineData("azp=12345")]
    [InlineData("azp=[\"evil\"]")]
    [InlineData("azp={}")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task AuthorizedPartyOfAnotherJsonType_NeverThrows(string overrides)
    {
        var token = Sign(GoogleHeader(), Payload(overrides), TestGoogleTokens.GoogleSigningKey.Rsa!);

        var exception = await Record.ExceptionAsync(() => ValidateAsync(token));

        exception.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task AudienceArrayWithOnlyOurClientId_IsAccepted_AndWithAnExtraAudienceIsRejected()
    {
        var single = Sign(GoogleHeader(), Payload($"aud=[\"{TestGoogleTokens.ClientId}\"]"), TestGoogleTokens.GoogleSigningKey.Rsa!);
        var multiple = Sign(GoogleHeader(), Payload($"aud=[\"{TestGoogleTokens.ClientId}\",\"{TestGoogleTokens.OtherClientId}\"]"), TestGoogleTokens.GoogleSigningKey.Rsa!);

        (await ValidateAsync(single)).IsValid.ShouldBeTrue();
        (await ValidateAsync(multiple)).Reason.ShouldBe(GoogleRejectionReason.InvalidAudience);
    }

    [Theory]
    [InlineData("email_verified=null")]
    [InlineData("email_verified=[true]")]
    [InlineData("email_verified={}")]
    [InlineData("email_verified=1")]
    [InlineData("email_verified=0")]
    [Trait("AC", "FEAT-003/US-2/S2")]
    public async Task EmailVerifiedOfAnyOtherJsonType_IsTreatedAsNotVerified(string overrides)
    {
        var token = Sign(GoogleHeader(), Payload(overrides), TestGoogleTokens.GoogleSigningKey.Rsa!);

        var result = await ValidateAsync(token);

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.EmailNotVerified);
        result.IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task EmailAsASingleElementArray_IsRejectedAsAMissingClaim()
    {
        // QA defect D-1, fixed: a text claim must be a real JSON string. The library would turn a one-element array into its
        // JSON text; that text must never become an email.
        var token = Sign(GoogleHeader(), Payload("email=[\"anna.k@gmail.com\"]"), TestGoogleTokens.GoogleSigningKey.Rsa!);

        var result = await ValidateAsync(token);

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Invalid);
        result.Reason.ShouldBe(GoogleRejectionReason.MissingClaim);
        result.Email.ShouldBeNull();
    }

    // ---- compact serialization abuse ----

    [Theory]
    [InlineData(" ")]
    [InlineData("Bearer ")]
    [InlineData("\n")]
    [InlineData("\t")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task ValidTokenWithPrefixOrWhitespaceAround_IsRejectedNeverThrown(string prefix)
    {
        var valid = Token().Build();

        await AssertRejectedAsync(prefix + valid);
        await AssertRejectedAsync(valid + prefix);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TokenWithEmptySignaturePart_AndRs256Header_IsRejected()
    {
        var parts = Token().Build().Split('.');

        await AssertRejectedAsync(parts[0] + "." + parts[1] + ".");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TokenWithAValidSignatureCopiedOntoAnotherPayload_IsRejected()
    {
        var google = Token().WithEmail("anna.k@gmail.com").Build().Split('.');
        var other = Token().WithEmail("victim@gmail.com").Build().Split('.');

        await AssertRejectedAsync(other[0] + "." + other[1] + "." + google[2]);
    }

    // ---- homoglyph / look-alike domains and Unicode ----

    [Theory]
    [InlineData("anna@gmаil.com")] // Cyrillic small a
    [InlineData("anna@gmail.со")] // Cyrillic s and o in the TLD
    [InlineData("anna@gmail.com.")] // trailing dot
    [InlineData("anna@xn--gmil-6qa.com")]
    [InlineData("anna@gmail.com.evil.example")]
    [InlineData("anna@gmail,com")]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task LookAlikeOfGmail_IsNeverAuthoritative(string email)
    {
        var result = await ValidateAsync(Token().WithEmail(email).Build());

        if (result.IsValid)
        {
            result.EmailAuthoritative.ShouldBeFalse(email);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S6")]
    public async Task EmailWithFullWidthLettersAndSurroundingSpaces_IsNormalisedLikeARegistrationEmailButNeverAuthoritative()
    {
        // SEC-F3-01: the email is folded for the account key, but Google's authority is decided on the raw claim, which is not
        // plain ASCII here.
        var result = await ValidateAsync(Token().WithEmail("  ＡＮＮＡ.Ｋ@Gmail.com ").Build());

        result.IsValid.ShouldBeTrue();
        result.Email.ShouldBe("anna.k@gmail.com");
        result.EmailAuthoritative.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task HostedDomainOfAParentDomain_DoesNotMakeASubdomainEmailAuthoritative()
    {
        var result = await ValidateAsync(Token().WithEmail("anna@mail.acme.example").WithHd("acme.example").Build());

        result.IsValid.ShouldBeTrue();
        result.EmailAuthoritative.ShouldBeFalse();
    }

    // ---- time zones ----

    [Theory]
    [InlineData("Pacific/Kiritimati")] // UTC+14
    [InlineData("Pacific/Pago_Pago")] // UTC-11
    [InlineData("Asia/Kolkata")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validation_DoesNotDependOnTheLocalTimeZoneOfTheHost(string zoneId)
    {
        _time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById(zoneId));
        var fresh = Token().Build();
        var tooOld = Token().IssuedAt(_now.AddMinutes(-6).AddSeconds(-1)).Build();
        var expired = Token().IssuedAt(_now.AddMinutes(-3)).ExpiresAt(_now.AddMinutes(-2)).Build();

        (await ValidateAsync(fresh)).IsValid.ShouldBeTrue();
        (await ValidateAsync(tooOld)).Reason.ShouldBe(GoogleRejectionReason.TooOld);
        (await ValidateAsync(expired)).Reason.ShouldBe(GoogleRejectionReason.Expired);
    }
}

/// <summary>
/// QA iteration 1 (PR A): the account rules and the replay ledger under hostile or unlucky sequences, through the real
/// validator, account service, redemption policy and store (only the database is replaced).
/// </summary>
public sealed class GoogleSignInQaFlowTests : IDisposable
{
    private const string Email = TestGoogleTokens.Email;
    private const string OtherVerifier = "b3RoZXItdmVyaWZpZXItMDAwMDAwMDAwMDAwMDAwMDAwMDA";

    private readonly AuthFlowFixture _flow = new();

    public void Dispose() => _flow.Dispose();

    // ---- replay window: no second presentation is ever accepted, at any second ----

    /// <summary>The ledger of the production store with an in-memory table that rejects duplicates like the SQL primary key.</summary>
    private sealed class DictionaryLedger : IGoogleSignInRedemptionLedger
    {
        private readonly Dictionary<string, DateTimeOffset> _rows = [];

        public int Count => _rows.Count;

        public Task DeleteExpiredAsync(DateTimeOffset expiredBefore, int maxRows, CancellationToken cancellationToken)
        {
            foreach (var key in _rows.Where(pair => pair.Value < expiredBefore).Take(maxRows).Select(pair => pair.Key).ToList())
            {
                _rows.Remove(key);
            }

            return Task.CompletedTask;
        }

        public Task InsertAsync(GoogleSignInRedemption redemption, CancellationToken cancellationToken)
        {
            if (!_rows.TryAdd(Convert.ToHexString(redemption.Nonce), redemption.ExpiresAt))
            {
                throw new DbUpdateException("duplicate key");
            }

            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData(3600)] // exp one hour away: bounded by the maximum age
    [InlineData(30)] // exp thirty seconds away: bounded by exp
    [InlineData(299)]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task ReplayLedger_OutlivesTheValidityOfTheToken_SoNoSecondPresentationIsEverRedeemedAgain(int lifetimeSeconds)
    {
        var start = new DateTimeOffset(2026, 10, 9, 12, 0, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(start);
        var keys = new FakeGoogleSigningKeySource();
        var validator = new GoogleIdTokenValidator(
            keys,
            Options.Create(new GoogleOptions { Enabled = true, ClientId = TestGoogleTokens.ClientId }),
            time,
            NullLogger<GoogleIdTokenValidator>.Instance);
        var ledger = new DictionaryLedger();
        var detector = new Mock<IUniqueConstraintDetector>();
        detector.Setup(d => d.IsUniqueViolation(It.IsAny<DbUpdateException>())).Returns(true);
        var store = new GoogleSignInRedemptionStore(ledger, detector.Object, time);
        var token = TestGoogleTokens.Valid(start).ExpiresAt(start.AddSeconds(lifetimeSeconds)).Build();

        var first = await validator.ValidateAsync(token, TestGoogleTokens.Verifier, TestContext.Current.CancellationToken);
        first.IsValid.ShouldBeTrue();
        (await store.TryRedeemAsync(first.NonceHash!, first.RedeemUntil, TestContext.Current.CancellationToken)).ShouldBeTrue();

        // Present the same proof again at every second until well after it can no longer validate, and run the ledger cleanup each time.
        var acceptedAgain = new List<int>();
        for (var second = 1; second <= 900; second++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            var again = await validator.ValidateAsync(token, TestGoogleTokens.Verifier, TestContext.Current.CancellationToken);
            if (!again.IsValid)
            {
                continue;
            }

            if (await store.TryRedeemAsync(again.NonceHash!, again.RedeemUntil, TestContext.Current.CancellationToken))
            {
                acceptedAgain.Add(second);
            }
        }

        acceptedAgain.ShouldBeEmpty("a proof that validated once must not be redeemable again while it still validates");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task TwoParallelPresentationsOfOneProof_RedeemItExactlyOnce()
    {
        var token = _flow.GoogleToken().Build();

        var statuses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => _flow.GoogleSignInStatusAsync(token), TestContext.Current.CancellationToken)));

        statuses.Count(status => status == 200).ShouldBe(1);
        statuses.Count(status => status == 401).ShouldBe(7);
        _flow.Identity.Store.Users.ShouldHaveSingleItem();
    }

    // ---- linking with hostile combinations ----

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task Workspace_HostedDomainOfAnotherDomain_DoesNotLinkAPasswordAccount()
    {
        const string Work = "anna@acme.example";
        await _flow.RegisterAsync(Work);
        var hash = _flow.Identity.Store.Users.Single().PasswordHash;

        var status = await _flow.GoogleSignInStatusAsync(_flow.GoogleToken().WithEmail(Work).WithHd("evil.example").Build());

        status.ShouldBe(409);
        _flow.Identity.Store.Users.Single().PasswordHash.ShouldBe(hash);
        _flow.Identity.Store.LoginsOf(_flow.Identity.Store.Users.Single().Id).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S6")]
    public async Task Link_FullWidthMixedCaseGoogleEmail_FindsTheAccountButIsNotLinkedBecauseTheRawClaimIsNotAscii()
    {
        // SEC-F3-01: a raw claim that only becomes a Gmail address after Unicode folding is not authoritative.
        await _flow.RegisterAsync("anna.k@gmail.com");
        var hash = _flow.Identity.Store.Users.Single().PasswordHash;

        var status = await _flow.GoogleSignInStatusAsync(_flow.GoogleToken().WithEmail("ＡＮＮＡ.Ｋ@GMAIL.COM").Build());

        status.ShouldBe(409);
        _flow.Identity.Store.Users.ShouldHaveSingleItem();
        _flow.Identity.Store.Users.Single().PasswordHash.ShouldBe(hash);
        _flow.Identity.Store.LoginsOf(_flow.Identity.Store.Users.Single().Id).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task PreHijack_AttackerSessionAndPasswordDieWhenTheOwnerLinks_EvenWithManySessions()
    {
        await _flow.RegisterAsync(Email, "Attacker-Pass-1");
        var sessions = new List<TokenResponse>();
        for (var i = 0; i < 5; i++)
        {
            sessions.Add(await _flow.LoginAsync(Email, "Attacker-Pass-1"));
        }

        (await _flow.GoogleSignInStatusAsync(_flow.GoogleToken().Build())).ShouldBe(200);

        foreach (var session in sessions)
        {
            (await _flow.RefreshStatusAsync(session.RefreshToken)).ShouldBe(401);
        }

        var login = await _flow.Login.HandleAsync(new LoginRequest(Email, "Attacker-Pass-1"), TestContext.Current.CancellationToken);
        login.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task ForgedGoogleToken_ForAVictimsPasswordAccount_ChangesNothing()
    {
        await _flow.RegisterAsync(Email);
        var session = await _flow.LoginAsync(Email);
        var user = _flow.Identity.Store.Users.Single();
        var hash = user.PasswordHash;
        var stamp = user.SecurityStamp;

        var forged = _flow.GoogleToken().SignedWithTheAttackersKey().Build();
        var unverified = _flow.GoogleToken().WithEmailVerified(false).WithNonceFor(OtherVerifier).Build();

        (await _flow.GoogleSignInStatusAsync(forged)).ShouldBe(401);
        (await _flow.GoogleSignInStatusAsync(unverified, OtherVerifier)).ShouldBe(401);

        user.PasswordHash.ShouldBe(hash);
        user.SecurityStamp.ShouldBe(stamp);
        _flow.Identity.Store.LoginsOf(user.Id).ShouldBeEmpty();
        (await _flow.RefreshStatusAsync(session.RefreshToken)).ShouldBe(200);
    }

    // ---- sessions bound to the security stamp ----

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S4")]
    public async Task GoogleSession_WhoseAccountLaterGetsANewSecurityStamp_CannotBeRefreshed()
    {
        var google = await _flow.GoogleSignInAsync();
        var user = _flow.Identity.Store.Users.Single();

        (await _flow.Identity.UserManager.UpdateSecurityStampAsync(user)).Succeeded.ShouldBeTrue();

        (await _flow.RefreshStatusAsync(google.RefreshToken)).ShouldBe(401);
    }

    // ---- password-less accounts on the password endpoint ----

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("ünï©ödé-Pässwörd-42-😀")]
    [Trait("AC", "FEAT-003/US-1/S7")]
    public async Task PasswordLogin_OfAGoogleOnlyAccount_IsTheGenericUnauthorizedForAnyPasswordText(string password)
    {
        await _flow.GoogleSignInAsync();

        var result = await _flow.Login.HandleAsync(new LoginRequest(Email, password), TestContext.Current.CancellationToken);

        var problem = result.Result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(401);
        problem.ProblemDetails.Detail.ShouldBe("Invalid email or password.");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S7")]
    public async Task PasswordLogin_OfAGoogleOnlyAccount_WithAHugePassword_IsStillTheGenericUnauthorized()
    {
        await _flow.GoogleSignInAsync();

        var result = await _flow.Login.HandleAsync(new LoginRequest(Email, new string('a', 200_000)), TestContext.Current.CancellationToken);

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S7")]
    public async Task PasswordLogin_OfAGoogleOnlyAccount_AndOfAnUnknownEmail_HaveTheSameBody()
    {
        await _flow.GoogleSignInAsync();

        var googleOnly = (await _flow.Login.HandleAsync(new LoginRequest(Email, "Sunny-Meadow-42"), TestContext.Current.CancellationToken)).Result.ShouldBeOfType<ProblemHttpResult>();
        var unknown = (await _flow.Login.HandleAsync(new LoginRequest("nobody@gmail.com", "Sunny-Meadow-42"), TestContext.Current.CancellationToken)).Result.ShouldBeOfType<ProblemHttpResult>();

        googleOnly.StatusCode.ShouldBe(unknown.StatusCode);
        googleOnly.ProblemDetails.Title.ShouldBe(unknown.ProblemDetails.Title);
        googleOnly.ProblemDetails.Detail.ShouldBe(unknown.ProblemDetails.Detail);
        googleOnly.ProblemDetails.Type.ShouldBe(unknown.ProblemDetails.Type);
    }
}

/// <summary>
/// QA iteration 1 (PR A): the response size cap and the stamp hasher at their exact edges, and the stored-hash shapes a
/// migrated or damaged row can have.
/// </summary>
public sealed class GoogleSignInBoundaryQaTests
{
    private sealed class FixedBodyHandler(Func<HttpContent> body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = body() });
    }

    /// <summary>A body with no Content-Length (like chunked transfer), so only the streaming limit of the retriever can stop it.</summary>
    private sealed class UnknownLengthContent(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(bytes, 0, bytes.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static GoogleDocumentRetriever Retriever(Func<HttpContent> body) => new(new HttpClient(new FixedBodyHandler(body)));

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task Retriever_BodyOfExactlyTheCap_IsAcceptedAndOneByteMoreIsRefused_WithOrWithoutContentLength()
    {
        var exact = new string('x', GoogleDocumentRetriever.MaxResponseBytes);
        var over = new string('x', GoogleDocumentRetriever.MaxResponseBytes + 1);

        (await Retriever(() => new StringContent(exact)).GetDocumentAsync(GoogleSigningKeySource.MetadataAddress, TestContext.Current.CancellationToken))
            .Length.ShouldBe(GoogleDocumentRetriever.MaxResponseBytes);
        (await Retriever(() => new StreamContent(new MemoryStream(Encoding.ASCII.GetBytes(exact)))).GetDocumentAsync(GoogleSigningKeySource.MetadataAddress, TestContext.Current.CancellationToken))
            .Length.ShouldBe(GoogleDocumentRetriever.MaxResponseBytes);

        (await Retriever(() => new UnknownLengthContent(Encoding.ASCII.GetBytes(exact))).GetDocumentAsync(GoogleSigningKeySource.MetadataAddress, TestContext.Current.CancellationToken))
            .Length.ShouldBe(GoogleDocumentRetriever.MaxResponseBytes);

        await Should.ThrowAsync<IOException>(() => Retriever(() => new UnknownLengthContent(Encoding.ASCII.GetBytes(over))).GetDocumentAsync(GoogleSigningKeySource.MetadataAddress, TestContext.Current.CancellationToken));
        await Should.ThrowAsync<IOException>(() => Retriever(() => new StringContent(over)).GetDocumentAsync(GoogleSigningKeySource.MetadataAddress, TestContext.Current.CancellationToken));
        await Should.ThrowAsync<IOException>(() => Retriever(() => new StreamContent(new MemoryStream(Encoding.ASCII.GetBytes(over)))).GetDocumentAsync(GoogleSigningKeySource.MetadataAddress, TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task Retriever_AddressOutsideTheAllowList_IsRefusedBeforeAnyRequest()
    {
        var requests = 0;
        var retriever = Retriever(() =>
        {
            requests++;
            return new StringContent("{}");
        });

        foreach (var address in new[] { "http://accounts.google.com/.well-known/openid-configuration", "https://www.googleapis.com.evil.example/oauth2/v3/certs", "https://evil.example/oauth2/v3/certs", "https://www.googleapis.com:8443/oauth2/v3/certs", "https://user:pw@www.googleapis.com/oauth2/v3/certs", "file:///etc/passwd", "//www.googleapis.com/oauth2/v3/certs", string.Empty })
        {
            await Should.ThrowAsync<IOException>(() => retriever.GetDocumentAsync(address, TestContext.Current.CancellationToken));
        }

        requests.ShouldBe(0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(31)]
    [InlineData(33)]
    [InlineData(64)]
    [Trait("AC", "FEAT-003/US-1/S4")]
    public void StampHasher_StoredHashOfAnyOtherLengthThanTheSha256_NeverMatches(int length)
    {
        SecurityStampHasher.Matches(new byte[length], "stamp").ShouldBeFalse();
        SecurityStampHasher.Matches(SecurityStampHasher.Hash("stamp").Concat(new byte[length]).Take(length).ToArray(), "stamp").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S4")]
    public void StampHasher_NullStoredHash_ThirtyTwoZeroBytes_AndAnotherStamp_NeverMatch_OnlyTheRightStampDoes()
    {
        var hash = SecurityStampHasher.Hash("stamp-1");

        SecurityStampHasher.Matches(null, "stamp-1").ShouldBeFalse();
        SecurityStampHasher.Matches(new byte[32], "stamp-1").ShouldBeFalse();
        SecurityStampHasher.Matches(new byte[32], null).ShouldBeFalse();
        SecurityStampHasher.Matches(new byte[32], string.Empty).ShouldBeFalse();
        SecurityStampHasher.Matches(hash, "stamp-2").ShouldBeFalse();
        SecurityStampHasher.Matches(hash, null).ShouldBeFalse();
        SecurityStampHasher.Matches(hash, "stamp-1").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S1")]
    public async Task Validator_NoLogEntry_ContainsTheTokenEvenWhenTheKeySourceThrowsAMessageWithIt()
    {
        var token = TestGoogleTokens.Valid(DateTimeOffset.UtcNow).Build();
        var keys = new FakeGoogleSigningKeySource { Failure = new InvalidOperationException("boom " + token) };
        var logger = new FakeLogger<GoogleIdTokenValidator>();
        var validator = new GoogleIdTokenValidator(keys, Options.Create(new GoogleOptions { Enabled = true, ClientId = TestGoogleTokens.ClientId }), TimeProvider.System, logger);

        var result = await validator.ValidateAsync(token, TestGoogleTokens.Verifier, TestContext.Current.CancellationToken);

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Unavailable);
        logger.Collector.GetSnapshot().ShouldNotBeEmpty();
        logger.Collector.GetSnapshot().ShouldAllBe(record => !record.Message.Contains(token, StringComparison.Ordinal) && !record.Message.Contains("eyJ", StringComparison.Ordinal));
    }
}
