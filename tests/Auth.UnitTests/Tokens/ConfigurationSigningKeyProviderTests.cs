using System.Security.Cryptography;
using System.Text;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.Tokens;

public sealed class ConfigurationSigningKeyProviderTests
{
    private static string Rfc7638Thumbprint(string privatePem)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privatePem);
        var parameters = rsa.ExportParameters(false);
        var json = $"{{\"e\":\"{Base64UrlEncoder.Encode(parameters.Exponent)}\",\"kty\":\"RSA\",\"n\":\"{Base64UrlEncoder.Encode(parameters.Modulus)}\"}}";
        return Base64UrlEncoder.Encode(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    [Trait("AC", "US-12/S1")]
    public void Constructor_ValidKey_UsesRfc7638ThumbprintAsKeyId()
    {
        using var provider = TestSigningKeys.Provider();

        provider.KeyId.ShouldBe(Rfc7638Thumbprint(TestSigningKeys.ActivePrivatePem));
        provider.SigningCredentials.Key.KeyId.ShouldBe(provider.KeyId);
        provider.SigningCredentials.Algorithm.ShouldBe(SecurityAlgorithms.RsaSha256);
    }

    [Fact]
    [Trait("AC", "US-12/S1")]
    public void Constructor_ValidKey_PublishesOnlyThePublicParametersOfTheActiveKey()
    {
        using var provider = TestSigningKeys.Provider();

        var published = provider.PublishedKeys.ShouldHaveSingleItem();

        published.KeyId.ShouldBe(provider.KeyId);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(TestSigningKeys.ActivePrivatePem);
        var parameters = rsa.ExportParameters(false);
        published.Modulus.ShouldBe(Base64UrlEncoder.Encode(parameters.Modulus));
        published.Exponent.ShouldBe(Base64UrlEncoder.Encode(parameters.Exponent));
        provider.ValidationKeys.ShouldHaveSingleItem().KeyId.ShouldBe(provider.KeyId);
    }

    [Fact]
    [Trait("AC", "US-12/S1")]
    public void Constructor_AdditionalPublicKey_IsPublishedAndUsedForValidationButNeverForSigning()
    {
        var rotationPublic = TestSigningKeys.PublicPemOf(TestSigningKeys.RotationPrivatePem);

        using var provider = TestSigningKeys.Provider(additionalPublicPems: rotationPublic);

        provider.PublishedKeys.Count.ShouldBe(2);
        provider.ValidationKeys.Count.ShouldBe(2);
        provider.PublishedKeys[1].KeyId.ShouldBe(Rfc7638Thumbprint(TestSigningKeys.RotationPrivatePem));
        provider.SigningCredentials.Key.KeyId.ShouldBe(provider.KeyId);
        provider.KeyId.ShouldNotBe(provider.PublishedKeys[1].KeyId);
    }

    [Fact]
    [Trait("AC", "US-12/S1")]
    public void Constructor_AdditionalKeyEqualToActiveKey_IsPublishedOnce()
    {
        var activePublic = TestSigningKeys.PublicPemOf(TestSigningKeys.ActivePrivatePem);

        using var provider = TestSigningKeys.Provider(additionalPublicPems: activePublic);

        provider.PublishedKeys.ShouldHaveSingleItem();
        provider.ValidationKeys.ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "US-12/S2")]
    public void Constructor_PrivateKeyInTheAdditionalPublicKeys_ThrowsNamingTheKeyWithoutKeyMaterial()
    {
        var privatePem = TestSigningKeys.RotationPrivatePem;

        var exception = Should.Throw<InvalidOperationException>(() => TestSigningKeys.Provider(additionalPublicPems: privatePem));

        exception.Message.ShouldContain("Jwt:AdditionalPublicKeysPem");
        exception.Message.ShouldNotContain("BEGIN");
        exception.Message.ShouldNotContain(privatePem.Split('\n')[1]);
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Constructor_MissingKey_ThrowsNamingTheKeyOnly()
    {
        var options = Options.Create(new JwtOptions { Issuer = TestSigningKeys.Issuer });

        var exception = Should.Throw<InvalidOperationException>(() => new ConfigurationSigningKeyProvider(options));

        exception.Message.ShouldContain("Jwt:SigningKey:PrivateKeyPem");
    }

    [Fact]
    [Trait("AC", "US-12/S2")]
    public void Constructor_PublicKeyInsteadOfPrivateKey_ThrowsWithoutKeyMaterial()
    {
        var publicPem = TestSigningKeys.PublicPemOf(TestSigningKeys.ActivePrivatePem);

        var exception = Should.Throw<InvalidOperationException>(() => TestSigningKeys.Provider(publicPem));

        exception.Message.ShouldContain("Jwt:SigningKey:PrivateKeyPem");
        exception.Message.ShouldNotContain("BEGIN");
        exception.Message.ShouldNotContain(publicPem.Split('\n')[1]);
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Constructor_KeySmallerThan2048Bits_ThrowsNamingTheKey()
    {
        var weak = TestSigningKeys.Generate(1024);

        var exception = Should.Throw<InvalidOperationException>(() => TestSigningKeys.Provider(weak));

        exception.Message.ShouldContain("Jwt:SigningKey:PrivateKeyPem");
        exception.Message.ShouldContain("2048");
        exception.Message.ShouldNotContain(weak.Split('\n')[1]);
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Constructor_GarbageKey_ThrowsWithoutEchoingTheValue()
    {
        const string garbage = "-----BEGIN PRIVATE KEY-----\nNOT-A-REAL-KEY-SENTINEL\n-----END PRIVATE KEY-----";

        var exception = Should.Throw<InvalidOperationException>(() => TestSigningKeys.Provider(garbage));

        exception.Message.ShouldContain("Jwt:SigningKey:PrivateKeyPem");
        exception.Message.ShouldNotContain("SENTINEL");
    }
}
