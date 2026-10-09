using System.Security.Cryptography;
using System.Text;
using Auth.Infrastructure.Google;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.Google;

/// <summary>
/// The validator against tokens that are built and signed in the test (see <see cref="TestGoogleTokens"/>): one case per
/// defect of the design's matrix, with the real <c>JsonWebTokenHandler</c>, a fake key source and a fake clock. No network.
/// </summary>
public sealed class GoogleIdTokenValidatorTests
{
    private static readonly DateTimeOffset _now = new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan _maxAge = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan _skew = TimeSpan.FromMinutes(1);

    private readonly FakeTimeProvider _time = new(_now);
    private readonly FakeGoogleSigningKeySource _keys = new();
    private readonly FakeLogger<GoogleIdTokenValidator> _logger = new();
    private readonly GoogleIdTokenValidator _validator;

    public GoogleIdTokenValidatorTests()
    {
        _validator = new GoogleIdTokenValidator(
            _keys,
            Options.Create(new GoogleOptions { Enabled = true, ClientId = TestGoogleTokens.ClientId, MaxTokenAge = _maxAge, ClockSkew = _skew }),
            _time,
            _logger);
    }

    private static GoogleTokenBuilder Token() => TestGoogleTokens.Valid(_now);

    private Task<GoogleIdTokenValidationResult> ValidateAsync(string token, string? verifier = TestGoogleTokens.Verifier) =>
        _validator.ValidateAsync(token, verifier, TestContext.Current.CancellationToken);

    private async Task AssertInvalidAsync(string token, GoogleRejectionReason reason, string? verifier = TestGoogleTokens.Verifier)
    {
        var result = await ValidateAsync(token, verifier);

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Invalid);
        result.Reason.ShouldBe(reason);
        result.IsValid.ShouldBeFalse();
        result.Subject.ShouldBeNull();
        result.Email.ShouldBeNull();
        result.NonceHash.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    [Trait("AC", "FEAT-003/US-12/S2")]
    public async Task Validate_ValidToken_ReturnsSubjectNormalisedEmailAuthoritativeFlagAndTheLedgerKey()
    {
        var result = await ValidateAsync(Token().WithEmail("Anna.K@Gmail.com").Build());

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Valid);
        result.IsValid.ShouldBeTrue();
        result.Subject.ShouldBe(TestGoogleTokens.Subject);
        result.Email.ShouldBe("anna.k@gmail.com");
        result.EmailAuthoritative.ShouldBeTrue();
        result.Reason.ShouldBeNull();
        result.NonceHash.ShouldBe(SHA256.HashData(Encoding.UTF8.GetBytes(TestGoogleTokens.Verifier)));
        result.NonceHash!.Length.ShouldBe(32);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_ValidToken_RedeemUntilIsTheEarlierOfExpiryAndMaxAgePlusSkew()
    {
        var byAge = await ValidateAsync(Token().Build());
        var byExpiry = await ValidateAsync(Token().ExpiresAt(_now.AddMinutes(2)).Build());

        byAge.RedeemUntil.ShouldBe(_now + _maxAge + _skew);
        byExpiry.RedeemUntil.ShouldBe(_now.AddMinutes(2) + _skew);
    }

    [Theory]
    [InlineData("https://accounts.google.com")]
    [InlineData("accounts.google.com")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_BothIssuersGoogleDocuments_AreAccepted(string issuer)
    {
        (await ValidateAsync(Token().WithIssuer(issuer).Build())).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public async Task Validate_ProfileClaimsInTheToken_AreIgnoredAndNeverReturned()
    {
        var result = await ValidateAsync(Token().Build());

        result.IsValid.ShouldBeTrue();
        typeof(GoogleIdTokenValidationResult).GetProperties().Select(property => property.Name).Order().ShouldBe(
            ["Email", "EmailAuthoritative", "IsValid", "NonceHash", "Outcome", "Reason", "RedeemUntil", "Subject"]);
        result.ToString().ShouldNotContain("Anna Kowalska");
        result.ToString().ShouldNotContain("avatar");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S5")]
    public async Task Validate_AnyOutcome_NeverCarriesTheTokenOrTheVerifier()
    {
        var token = Token().Build();

        foreach (var result in new[] { await ValidateAsync(token), await ValidateAsync(TestGoogleTokens.TamperPayload(token)), await ValidateAsync(Token().WithEmailVerified(false).Build()) })
        {
            var text = result.ToString();
            text.ShouldNotContain("eyJ");
            text.ShouldNotContain(TestGoogleTokens.Verifier);
            text.ShouldNotContain(token);
        }
    }

    // ---- signature, algorithm, issuer, audience ----

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_SignedWithAKeyGoogleDoesNotPublish_IsInvalidSignatureEvenWithAPublishedKeyId()
    {
        await AssertInvalidAsync(Token().SignedWithTheAttackersKey().Build(), GoogleRejectionReason.InvalidSignature);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_TamperedPayload_IsInvalidSignature()
    {
        await AssertInvalidAsync(TestGoogleTokens.TamperPayload(Token().Build()), GoogleRejectionReason.InvalidSignature);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_TamperedSignature_IsInvalidSignature()
    {
        await AssertInvalidAsync(TestGoogleTokens.TamperSignature(Token().Build()), GoogleRejectionReason.InvalidSignature);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_AlgNoneUnsignedToken_IsRejected()
    {
        var result = await ValidateAsync(Token().WithAlgNone().Build());

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Invalid);
        result.Reason.ShouldBeOneOf(GoogleRejectionReason.InvalidSignature, GoogleRejectionReason.Malformed);
        result.IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_Hs256SignedWithThePublicKeyAsSecret_IsRejected()
    {
        await AssertInvalidAsync(Token().WithHs256UsingThePublicKey().Build(), GoogleRejectionReason.InvalidSignature);
    }

    [Theory]
    [InlineData(SecurityAlgorithms.RsaSha384)]
    [InlineData(SecurityAlgorithms.RsaSha512)]
    [InlineData(SecurityAlgorithms.RsaSsaPssSha256)]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_AnotherRsaAlgorithmThanRs256_IsRejectedEvenWithTheRightKey(string algorithm)
    {
        await AssertInvalidAsync(Token().WithAlgorithm(algorithm).Build(), GoogleRejectionReason.InvalidSignature);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_TokenWithoutKeyId_IsRejectedWithoutAnyKeyRefresh()
    {
        await AssertInvalidAsync(Token().WithoutKeyId().Build(), GoogleRejectionReason.InvalidSignature);

        _keys.RefreshRequests.ShouldBe(0);
    }

    [Theory]
    [InlineData("https://accounts.google.com.evil.example")]
    [InlineData("https://evil.example")]
    [InlineData("http://accounts.google.com")]
    [InlineData("accounts.google.com/")]
    [InlineData("")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_WrongIssuer_IsInvalidIssuer(string issuer)
    {
        await AssertInvalidAsync(Token().WithIssuer(issuer).Build(), GoogleRejectionReason.InvalidIssuer);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_MissingIssuer_IsRejected()
    {
        var result = await ValidateAsync(Token().Without("iss").Build());

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Invalid);
        result.Reason.ShouldBeOneOf(GoogleRejectionReason.InvalidIssuer, GoogleRejectionReason.MissingClaim);
    }

    [Theory]
    [InlineData(TestGoogleTokens.OtherClientId)]
    [InlineData("")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_AudienceOfAnotherApplication_IsInvalidAudience(string audience)
    {
        await AssertInvalidAsync(Token().WithAudience(audience).Build(), GoogleRejectionReason.InvalidAudience);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_MissingAudience_IsRejected()
    {
        var result = await ValidateAsync(Token().Without("aud").Build());

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Invalid);
        result.Reason.ShouldBeOneOf(GoogleRejectionReason.InvalidAudience, GoogleRejectionReason.MissingClaim);
    }

    // ---- lifetime and age ----

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_ExpiredToken_IsExpired()
    {
        // Issued 3 minutes ago, expired 2 minutes ago (beyond the one minute of skew).
        var token = Token().IssuedAt(_now.AddMinutes(-3)).ExpiresAt(_now.AddMinutes(-2)).Build();

        await AssertInvalidAsync(token, GoogleRejectionReason.Expired);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_TokenThatExpiredWithinTheClockSkew_IsStillAccepted()
    {
        var token = Token().IssuedAt(_now.AddMinutes(-2)).ExpiresAt(_now.AddSeconds(-30)).Build();

        (await ValidateAsync(token)).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_MissingExpiry_IsRejected()
    {
        var result = await ValidateAsync(Token().Without("exp").Build());

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Invalid);
        result.Reason.ShouldBe(GoogleRejectionReason.MissingClaim);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_IssuedMoreThanMaxAgePlusSkewAgo_IsTooOldEvenWhenNotExpired()
    {
        await AssertInvalidAsync(Token().IssuedAt(_now - _maxAge - _skew - TimeSpan.FromSeconds(1)).Build(), GoogleRejectionReason.TooOld);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_IssuedExactlyAtTheAgeLimit_IsAccepted()
    {
        (await ValidateAsync(Token().IssuedAt(_now - _maxAge - _skew).Build())).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_IssuedInTheFutureBeyondTheSkew_IsRejected()
    {
        await AssertInvalidAsync(Token().IssuedAt(_now + _skew + TimeSpan.FromSeconds(1)).Build(), GoogleRejectionReason.NotYetValid);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_IssuedInTheFutureWithinTheSkew_IsAccepted()
    {
        (await ValidateAsync(Token().IssuedAt(_now + _skew).Build())).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_MissingIssuedAt_IsMissingClaim()
    {
        await AssertInvalidAsync(Token().Without("iat").Build(), GoogleRejectionReason.MissingClaim);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_IssuedAtThatIsNotANumber_IsRejected()
    {
        var result = await ValidateAsync(Token().With("iat", "yesterday").Build());

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Invalid);
        result.Reason.ShouldBeOneOf(GoogleRejectionReason.MissingClaim, GoogleRejectionReason.Malformed);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_AgeLimitFollowsTheConfiguredMaximum()
    {
        var strict = new GoogleIdTokenValidator(
            _keys,
            Options.Create(new GoogleOptions { Enabled = true, ClientId = TestGoogleTokens.ClientId, MaxTokenAge = TimeSpan.FromMinutes(1), ClockSkew = TimeSpan.Zero }),
            _time,
            _logger);

        var tooOld = await strict.ValidateAsync(Token().IssuedAt(_now.AddSeconds(-61)).Build(), TestGoogleTokens.Verifier, TestContext.Current.CancellationToken);
        var fresh = await strict.ValidateAsync(Token().IssuedAt(_now.AddSeconds(-59)).Build(), TestGoogleTokens.Verifier, TestContext.Current.CancellationToken);

        tooOld.Reason.ShouldBe(GoogleRejectionReason.TooOld);
        fresh.IsValid.ShouldBeTrue();
    }

    // ---- audience hygiene (defence in depth) ----

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_AudienceArrayThatContainsOurClientId_IsRejected()
    {
        await AssertInvalidAsync(Token().With("aud", new[] { TestGoogleTokens.ClientId, TestGoogleTokens.OtherClientId }).Build(), GoogleRejectionReason.InvalidAudience);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_AuthorizedPartyOfAnotherClient_IsRejected()
    {
        await AssertInvalidAsync(Token().With("azp", TestGoogleTokens.OtherClientId).Build(), GoogleRejectionReason.InvalidAudience);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_AuthorizedPartyIsOurClientOrAbsent_IsAccepted()
    {
        (await ValidateAsync(Token().Build())).IsValid.ShouldBeTrue();
        (await ValidateAsync(Token().Without("azp").Build())).IsValid.ShouldBeTrue();
    }

    // ---- sub, email, nonce ----

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_MissingSubject_IsMissingClaim()
    {
        await AssertInvalidAsync(Token().Without("sub").Build(), GoogleRejectionReason.MissingClaim);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("tab\there")]
    [InlineData("café")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_SubjectOutsideThePrintableAsciiRange_IsMissingClaim(string subject)
    {
        await AssertInvalidAsync(Token().WithSubject(subject).Build(), GoogleRejectionReason.MissingClaim);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_SubjectOf256Characters_IsMissingClaimAnd255IsAccepted()
    {
        await AssertInvalidAsync(Token().WithSubject(new string('1', 256)).Build(), GoogleRejectionReason.MissingClaim);
        (await ValidateAsync(Token().WithSubject(new string('1', 255)).Build())).Subject.ShouldBe(new string('1', 255));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_MissingEmail_IsMissingClaim()
    {
        await AssertInvalidAsync(Token().Without("email").Build(), GoogleRejectionReason.MissingClaim);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no-at-sign")]
    [InlineData("two@@gmail.com")]
    [InlineData("a@b@gmail.com")]
    [InlineData("@gmail.com")]
    [InlineData("anna@")]
    [InlineData("an na@gmail.com")]
    [InlineData("anna​@gmail.com")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_EmailThatIsNotOneAddress_IsMissingClaim(string email)
    {
        await AssertInvalidAsync(Token().WithEmail(email).Build(), GoogleRejectionReason.MissingClaim);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_EmailLongerThan254Characters_IsMissingClaim()
    {
        var email = new string('a', 250) + "@gmail.com";

        await AssertInvalidAsync(Token().WithEmail(email).Build(), GoogleRejectionReason.MissingClaim);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_MissingNonce_IsMissingClaim()
    {
        await AssertInvalidAsync(Token().Without("nonce").Build(), GoogleRejectionReason.MissingClaim);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_NonceOfAnotherVerifier_IsNonceMismatch()
    {
        await AssertInvalidAsync(Token().WithNonceFor("another-verifier-the-attacker-does-not-know-1").Build(), GoogleRejectionReason.NonceMismatch);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("wrong-verifier")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_MissingOrWrongVerifier_IsNonceMismatch(string? verifier)
    {
        await AssertInvalidAsync(Token().Build(), GoogleRejectionReason.NonceMismatch, verifier);
    }

    [Theory]
    [InlineData("not base64 url!")]
    [InlineData("AAAA")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_NonceThatIsNotThe32ByteHashEncoding_IsNonceMismatch(string nonce)
    {
        await AssertInvalidAsync(Token().With("nonce", nonce).Build(), GoogleRejectionReason.NonceMismatch);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_NonceBytesComparedAsDecodedBytes_PaddedBase64OfTheSameHashIsNotAccepted()
    {
        var padded = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(TestGoogleTokens.Verifier)));

        await AssertInvalidAsync(Token().With("nonce", padded).Build(), GoogleRejectionReason.NonceMismatch);
    }

    // ---- email_verified (checked last) ----

    [Theory]
    [InlineData(false)]
    [Trait("AC", "FEAT-003/US-2/S2")]
    public async Task Validate_EmailNotVerified_IsEmailNotVerifiedWithTheClaimsOfTheProof(bool verified)
    {
        var result = await ValidateAsync(Token().WithEmailVerified(verified).Build());

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.EmailNotVerified);
        result.Reason.ShouldBe(GoogleRejectionReason.UnverifiedEmail);
        result.IsValid.ShouldBeFalse();
        result.Subject.ShouldBe(TestGoogleTokens.Subject);
        result.Email.ShouldBe(TestGoogleTokens.Email);
        result.NonceHash.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S2")]
    public async Task Validate_MissingEmailVerified_IsEmailNotVerified()
    {
        (await ValidateAsync(Token().Without("email_verified").Build())).Outcome.ShouldBe(GoogleIdTokenOutcome.EmailNotVerified);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S2")]
    public async Task Validate_EmailVerifiedAsTheStringTrue_IsAccepted()
    {
        (await ValidateAsync(Token().WithEmailVerified("true").Build())).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("false")]
    [InlineData("TRUE")]
    [InlineData("yes")]
    [InlineData("")]
    [Trait("AC", "FEAT-003/US-2/S2")]
    public async Task Validate_EmailVerifiedAsAnyOtherString_IsEmailNotVerified(string value)
    {
        (await ValidateAsync(Token().WithEmailVerified(value).Build())).Outcome.ShouldBe(GoogleIdTokenOutcome.EmailNotVerified);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S2")]
    public async Task Validate_EmailVerifiedAsANumber_IsEmailNotVerified()
    {
        (await ValidateAsync(Token().WithEmailVerified(1).Build())).Outcome.ShouldBe(GoogleIdTokenOutcome.EmailNotVerified);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S2")]
    public async Task Validate_UnverifiedEmailOnAnOtherwiseInvalidToken_IsInvalidAndNeverTellsTheEmailWasUnverified()
    {
        await AssertInvalidAsync(Token().WithEmailVerified(false).SignedWithTheAttackersKey().Build(), GoogleRejectionReason.InvalidSignature);
        await AssertInvalidAsync(Token().WithEmailVerified(false).WithAudience(TestGoogleTokens.OtherClientId).Build(), GoogleRejectionReason.InvalidAudience);
        await AssertInvalidAsync(Token().WithEmailVerified(false).Build(), GoogleRejectionReason.NonceMismatch, verifier: "wrong-verifier");
        await AssertInvalidAsync(Token().WithEmailVerified(false).IssuedAt(_now.AddHours(-1)).ExpiresAt(_now.AddHours(1)).Build(), GoogleRejectionReason.TooOld);
        await AssertInvalidAsync(Token().WithEmailVerified(false).Without("sub").Build(), GoogleRejectionReason.MissingClaim);
    }

    // ---- authoritative email (DQ1) ----

    [Theory]
    [InlineData("anna.k@gmail.com", null, true)]
    [InlineData("anna.k@googlemail.com", null, true)]
    [InlineData("Anna.K@GMAIL.COM", null, true)]
    [InlineData("anna@acme.example", "acme.example", true)]
    [InlineData("anna@acme.example", "ACME.example", true)]
    [InlineData("anna@acme.example", "other.example", false)]
    [InlineData("anna@acme.example", null, false)]
    [InlineData("anna@outlook.com", null, false)]
    [InlineData("anna@evilgmail.com", null, false)]
    [InlineData("anna@gmail.com.evil.example", null, false)]
    [InlineData("anna@mail.gmail.com", null, false)]
    [InlineData("anna@acme.example", "", false)]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task Validate_AuthoritativeFlag_OnlyForGmailOrAMatchingHostedDomain(string email, string? hostedDomain, bool authoritative)
    {
        var builder = Token().WithEmail(email);
        if (hostedDomain is not null)
        {
            builder.WithHd(hostedDomain);
        }

        var result = await ValidateAsync(builder.Build());

        result.IsValid.ShouldBeTrue();
        result.EmailAuthoritative.ShouldBe(authoritative);
    }

    [Theory]
    [InlineData("anna@ｇｍａｉｌ.com", null)]
    [InlineData("anna@gmail.com ", null)]
    [InlineData(" anna@gmail.com", null)]
    [InlineData("ａnna@gmail.com", null)]
    [InlineData("anna@gmaıl.com", null)]
    [InlineData("anna@ａcme.example", "acme.example")]
    [InlineData("anna@acme.example ", "acme.example")]
    [InlineData("anna@acme.example", " acme.example")]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task Validate_RawClaimThatIsNotPlainAscii_IsNeverAuthoritativeEvenWhenItFoldsToAGoogleDomain(string rawEmail, string? hostedDomain)
    {
        // SEC-F3-01: the decision is made on the raw claim, before NFKC and lower-casing.
        var builder = Token().WithEmail(rawEmail);
        if (hostedDomain is not null)
        {
            builder.WithHd(hostedDomain);
        }

        var result = await ValidateAsync(builder.Build());

        if (result.IsValid)
        {
            result.EmailAuthoritative.ShouldBeFalse(rawEmail);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task Validate_FullWidthLocalPartOnAnAsciiGmailDomain_IsStillNotAuthoritative()
    {
        var result = await ValidateAsync(Token().WithEmail("ＡＮＮＡ@gmail.com").Build());

        result.IsValid.ShouldBeTrue();
        result.Email.ShouldBe("anna@gmail.com");
        result.EmailAuthoritative.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task Validate_AsciiGmailInAnyCase_IsAuthoritative()
    {
        (await ValidateAsync(Token().WithEmail("Anna.K@GMAIL.COM").Build())).EmailAuthoritative.ShouldBeTrue();
        (await ValidateAsync(Token().WithEmail("anna@GoogleMail.com").Build())).EmailAuthoritative.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task Validate_HostedDomainThatIsNotAString_IsRejected()
    {
        await AssertInvalidAsync(Token().WithEmail("anna@acme.example").With("hd", 42).Build(), GoogleRejectionReason.MissingClaim);
    }

    // ---- text claims must be JSON strings (QA D-1) ----

    private static readonly string[] _emailInAnArray = ["anna.k@gmail.com"];

    public static TheoryData<string, object> NonStringValues() => new()
    {
        { "number", 12345 },
        { "boolean", true },
        { "array", _emailInAnArray },
        { "object", new Dictionary<string, string> { ["value"] = "anna.k@gmail.com" } },
    };

    [Theory]
    [MemberData(nameof(NonStringValues))]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_EmailThatIsNotAJsonString_IsRejectedAsAMissingClaim(string kind, object value)
    {
        await AssertInvalidAsync(Token().With("email", value).Build(), GoogleRejectionReason.MissingClaim);
        kind.ShouldNotBeNullOrEmpty();
    }

    [Theory]
    [MemberData(nameof(NonStringValues))]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_SubjectThatIsNotAJsonString_IsRejected(string kind, object value)
    {
        // The library may already refuse the payload as malformed; if it does not, our own check rejects the claim.
        var result = await ValidateAsync(Token().With("sub", value).Build());

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Invalid, kind);
        result.Reason.ShouldBeOneOf(GoogleRejectionReason.Malformed, GoogleRejectionReason.MissingClaim);
    }

    [Theory]
    [MemberData(nameof(NonStringValues))]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_NonceThatIsNotAJsonString_IsRejectedAsAMissingClaim(string kind, object value)
    {
        await AssertInvalidAsync(Token().With("nonce", value).Build(), GoogleRejectionReason.MissingClaim);
        kind.ShouldNotBeNullOrEmpty();
    }

    [Theory]
    [MemberData(nameof(NonStringValues))]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task Validate_HostedDomainThatIsNotAJsonString_IsRejectedAsAMissingClaim(string kind, object value)
    {
        await AssertInvalidAsync(Token().WithHd("acme.example").With("hd", value).Build(), GoogleRejectionReason.MissingClaim);
        kind.ShouldNotBeNullOrEmpty();
    }

    [Theory]
    [MemberData(nameof(NonStringValues))]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task Validate_AuthorizedPartyThatIsNotAJsonString_IsRejected(string kind, object value)
    {
        // The library may already refuse the payload as malformed; if it does not, our own check rejects it as a wrong audience.
        var result = await ValidateAsync(Token().With("azp", value).Build());

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Invalid, kind);
        result.Reason.ShouldBeOneOf(GoogleRejectionReason.Malformed, GoogleRejectionReason.InvalidAudience);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S2")]
    public async Task Validate_NonStringTextClaimOnAnUnverifiedToken_IsInvalidNotUnverified()
    {
        await AssertInvalidAsync(Token().WithEmailVerified(false).With("email", _emailInAnArray).Build(), GoogleRejectionReason.MissingClaim);
    }

    // ---- key rotation and outages ----

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S2")]
    public async Task Validate_UnknownKeyId_RequestsOneRefreshAndRetriesOnce()
    {
        _keys.Keys.Clear();
        _keys.Keys.Add(TestGoogleTokens.RotatedGoogleKey);
        _keys.AfterRefresh = () =>
        {
            _keys.Keys.Clear();
            _keys.Keys.Add(TestGoogleTokens.GoogleKey);
        };

        var result = await ValidateAsync(Token().Build());

        result.IsValid.ShouldBeTrue();
        _keys.RefreshRequests.ShouldBe(1);
        _keys.GetKeysCalls.ShouldBe(1);
        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 3402 && record.Level == LogLevel.Information);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S2")]
    public async Task Validate_UnknownKeyIdThatStaysUnknownAfterTheRefresh_IsInvalidSignatureWithOneRefreshOnly()
    {
        _keys.Keys.Clear();
        _keys.Keys.Add(TestGoogleTokens.RotatedGoogleKey);

        await AssertInvalidAsync(Token().Build(), GoogleRejectionReason.InvalidSignature);

        _keys.RefreshRequests.ShouldBe(1);
        _keys.GetKeysCalls.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S2")]
    public async Task Validate_KnownKey_DoesNotRefreshAnything()
    {
        await ValidateAsync(Token().Build());

        _keys.RefreshRequests.ShouldBe(0);
        _keys.GetKeysCalls.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task Validate_KeySourceThrows_IsUnavailableAndLogsOnlyTheExceptionType()
    {
        _keys.Failure = new InvalidOperationException("secret detail https://internal.example/path?token=abc");

        var result = await ValidateAsync(Token().Build());

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Unavailable);
        result.IsValid.ShouldBeFalse();
        var record = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(3401);
        record.Level.ShouldBe(LogLevel.Error);
        record.Message.ShouldContain(nameof(InvalidOperationException));
        record.Message.ShouldNotContain("secret detail");
        record.Message.ShouldNotContain("internal.example");
        record.Exception.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task Validate_KeySourceFailsOnTheRetryAfterARefresh_IsUnavailable()
    {
        _keys.Keys.Clear();
        _keys.Keys.Add(TestGoogleTokens.RotatedGoogleKey);
        _keys.AfterRefresh = () => _keys.Failure = new HttpRequestException("down");

        var result = await ValidateAsync(Token().Build());

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Unavailable);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task Validate_KeyFetchTimesOutWithoutTheCallerCancelling_IsUnavailable()
    {
        _keys.Failure = new TaskCanceledException("timeout");

        (await ValidateAsync(Token().Build())).Outcome.ShouldBe(GoogleIdTokenOutcome.Unavailable);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task Validate_CallerCancels_PropagatesTheCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        _keys.Failure = new OperationCanceledException(cancellation.Token);

        await Should.ThrowAsync<OperationCanceledException>(() => _validator.ValidateAsync(Token().Build(), TestGoogleTokens.Verifier, cancellation.Token));
    }

    // ---- malformed input ----

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S7")]
    public async Task Validate_FivePartJweOrNonJws_IsMalformedWithoutTouchingTheKeys()
    {
        var token = Token().Build();

        await AssertInvalidAsync(token + ".extra.part", GoogleRejectionReason.Malformed);
        await AssertInvalidAsync("a.b.c.d.e", GoogleRejectionReason.Malformed);
        await AssertInvalidAsync("not-a-token", GoogleRejectionReason.Malformed);
        await AssertInvalidAsync("one.dot", GoogleRejectionReason.Malformed);
        await AssertInvalidAsync(string.Empty, GoogleRejectionReason.Malformed);

        _keys.GetKeysCalls.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S7")]
    public async Task Validate_NullToken_IsMalformed()
    {
        var result = await _validator.ValidateAsync(null, TestGoogleTokens.Verifier, TestContext.Current.CancellationToken);

        result.Reason.ShouldBe(GoogleRejectionReason.Malformed);
        _keys.GetKeysCalls.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S7")]
    public async Task Validate_TokenLongerThan4096Characters_IsMalformedWithoutTouchingTheKeys()
    {
        var token = Token().With("padding", new string('x', 5000)).Build();

        token.Length.ShouldBeGreaterThan(4096);
        await AssertInvalidAsync(token, GoogleRejectionReason.Malformed);
        _keys.GetKeysCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData("a.b.c")]
    [InlineData("!!!.???.***")]
    [InlineData("ey" + "JhbGciOiJSUzI1NiJ9.e30.c2ln")]
    [Trait("AC", "FEAT-003/US-2/S7")]
    public async Task Validate_GarbageWithThreeParts_IsRejectedAndNeverThrows(string token)
    {
        var result = await ValidateAsync(token);

        result.Outcome.ShouldBe(GoogleIdTokenOutcome.Invalid);
        result.IsValid.ShouldBeFalse();
    }

    // ---- logging ----

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S5")]
    public async Task Validate_NoOutcome_WritesTheTokenTheVerifierOrTheEmailToTheLog()
    {
        var token = Token().Build();
        _keys.Failure = new InvalidOperationException(token);
        await ValidateAsync(token);
        _keys.Failure = null;
        await ValidateAsync(TestGoogleTokens.TamperPayload(token));
        await ValidateAsync(token);

        foreach (var record in _logger.Collector.GetSnapshot())
        {
            record.Message.ShouldNotContain("eyJ");
            record.Message.ShouldNotContain(TestGoogleTokens.Verifier);
            record.Message.ShouldNotContain(TestGoogleTokens.Email);
            record.Message.ShouldNotContain(TestGoogleTokens.Subject);
        }
    }
}
