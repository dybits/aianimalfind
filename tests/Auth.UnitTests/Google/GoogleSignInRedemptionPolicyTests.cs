using System.Security.Cryptography;
using System.Text;
using Auth.Infrastructure.Google;
using Auth.UnitTests.TestSupport;

namespace Auth.UnitTests.Google;

/// <summary>The pure rules of the replay ledger: the key that is stored and how long the row is kept.</summary>
public sealed class GoogleSignInRedemptionPolicyTests
{
    private static readonly DateTimeOffset _issuedAt = new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public void HashVerifier_IsTheSha256OfTheAsciiVerifierWith32Bytes()
    {
        var hash = GoogleSignInRedemptionPolicy.HashVerifier(TestGoogleTokens.Verifier);

        hash.Length.ShouldBe(GoogleSignInRedemptionPolicy.NonceHashLength);
        hash.ShouldBe(SHA256.HashData(Encoding.ASCII.GetBytes(TestGoogleTokens.Verifier)));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public void HashVerifier_IsDeterministicAndDiffersPerVerifier()
    {
        GoogleSignInRedemptionPolicy.HashVerifier("verifier-one").ShouldBe(GoogleSignInRedemptionPolicy.HashVerifier("verifier-one"));
        GoogleSignInRedemptionPolicy.HashVerifier("verifier-one").ShouldNotBe(GoogleSignInRedemptionPolicy.HashVerifier("verifier-two"));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public void HashVerifier_EncodedAsBase64Url_IsExactlyTheNonceAClientSendsToGoogle()
    {
        TestGoogleTokens.Base64Url(GoogleSignInRedemptionPolicy.HashVerifier(TestGoogleTokens.Verifier)).ShouldBe(TestGoogleTokens.NonceFor(TestGoogleTokens.Verifier));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public void ExpiresAt_TokenExpiringAfterTheMaxAge_IsIssuedAtPlusMaxAgePlusSkew()
    {
        var expiresAt = GoogleSignInRedemptionPolicy.ExpiresAt(_issuedAt.AddHours(1), _issuedAt, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(1));

        expiresAt.ShouldBe(_issuedAt.AddMinutes(6));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public void ExpiresAt_TokenExpiringBeforeTheMaxAge_IsItsExpiryPlusSkew()
    {
        var expiresAt = GoogleSignInRedemptionPolicy.ExpiresAt(_issuedAt.AddMinutes(2), _issuedAt, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(1));

        expiresAt.ShouldBe(_issuedAt.AddMinutes(3));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public void ExpiresAt_WithoutSkew_IsTheEarlierOfTheTwo()
    {
        GoogleSignInRedemptionPolicy.ExpiresAt(_issuedAt.AddMinutes(5), _issuedAt, TimeSpan.FromMinutes(5), TimeSpan.Zero).ShouldBe(_issuedAt.AddMinutes(5));
        GoogleSignInRedemptionPolicy.ExpiresAt(_issuedAt.AddMinutes(4), _issuedAt, TimeSpan.FromMinutes(5), TimeSpan.Zero).ShouldBe(_issuedAt.AddMinutes(4));
    }
}
