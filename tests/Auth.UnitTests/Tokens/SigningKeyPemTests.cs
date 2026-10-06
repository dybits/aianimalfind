using System.Security.Cryptography;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;

namespace Auth.UnitTests.Tokens;

/// <summary>
/// <c>Jwt:SigningKey:PrivateKeyPem</c> accepts exactly one documented format: an unencrypted PKCS#8 RSA key of at
/// least 2048 bits. The keys are generated here; none is committed.
/// </summary>
public sealed class SigningKeyPemTests
{
    private const string Sentinel = "NOT-A-REAL-KEY-SENTINEL";

    [Theory]
    [InlineData(2048)]
    [InlineData(3072)]
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void TryImportPrivateKey_Pkcs8Rsa_IsAccepted(int bits)
    {
        using var rsa = SigningKeyPem.TryImportPrivateKey(TestSigningKeys.Generate(bits), out var problem);

        rsa.ShouldNotBeNull();
        rsa.KeySize.ShouldBe(bits);
        problem.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void TryImportPrivateKey_Pkcs8WithSurroundingWhitespaceAndWindowsLineEndings_IsAccepted()
    {
        var pem = "\r\n  " + TestSigningKeys.Generate(2048).Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n";

        using var rsa = SigningKeyPem.TryImportPrivateKey(pem, out _);

        rsa.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void TryImportPrivateKey_Pkcs1RsaPrivateKey_IsRejected()
    {
        using var source = RSA.Create(2048);

        AssertRejected(source.ExportRSAPrivateKeyPem(), "PKCS#8");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void TryImportPrivateKey_EncryptedPkcs8_IsRejected()
    {
        using var source = RSA.Create(2048);
        var pem = source.ExportEncryptedPkcs8PrivateKeyPem(
            Sentinel,
            new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000));

        AssertRejected(pem, "PKCS#8");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void TryImportPrivateKey_TwoPkcs8Blocks_IsRejected()
    {
        AssertRejected(TestSigningKeys.Generate(2048) + TestSigningKeys.Generate(2048), "PKCS#8");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void TryImportPrivateKey_Pkcs8BlockFollowedByAPublicKeyBlock_IsRejected()
    {
        var privatePem = TestSigningKeys.Generate(2048);

        AssertRejected(privatePem + TestSigningKeys.PublicPemOf(privatePem), "PKCS#8");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void TryImportPrivateKey_Pkcs8WithTrailingBytesInsideTheBlock_IsRejected()
    {
        using var source = RSA.Create(2048);
        byte[] der = [.. source.ExportPkcs8PrivateKey(), 0x00, 0x01, 0x02];
        var pem = new string(PemEncoding.Write("PRIVATE KEY", der));

        AssertRejected(pem, "PKCS#8");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void TryImportPrivateKey_EllipticCurvePkcs8_IsRejected()
    {
        using var ec = ECDsa.Create();

        AssertRejected(ec.ExportPkcs8PrivateKeyPem(), "PKCS#8");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void TryImportPrivateKey_Pkcs8Of1024Bits_IsRejectedForItsSize()
    {
        AssertRejected(TestSigningKeys.Generate(1024), "2048 bits");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void TryImportPrivateKey_PublicKey_IsRejected()
    {
        AssertRejected(TestSigningKeys.PublicPemOf(TestSigningKeys.ActivePrivatePem), "PKCS#8");
    }

    [Theory]
    [InlineData(Sentinel)]
    [InlineData("-----BEGIN PRIVATE KEY-----\n" + Sentinel + "\n-----END PRIVATE KEY-----")]
    [InlineData("-----BEGIN PRIVATE KEY-----\nQUJD" + Sentinel + "\n-----END PRIVATE KEY-----")]
    [InlineData("-----BEGIN PRIVATE KEY-----\nQUJDRA==\n-----END PRIVATE KEY-----")]
    [InlineData("")]
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void TryImportPrivateKey_Garbage_IsRejectedWithoutEchoingTheValue(string pem)
    {
        AssertRejected(pem, "PKCS#8");
    }

    private static void AssertRejected(string pem, string expectedProblemPart)
    {
        var rsa = SigningKeyPem.TryImportPrivateKey(pem, out var problem);

        rsa.ShouldBeNull();
        var text = problem.ShouldNotBeNull();
        text.ShouldContain(expectedProblemPart);
        text.ShouldNotContain(Sentinel);
        text.ShouldNotContain("BEGIN");
        text.ShouldNotContain("MII");
    }
}
