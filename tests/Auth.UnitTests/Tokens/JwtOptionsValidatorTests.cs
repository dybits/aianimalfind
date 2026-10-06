using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;

namespace Auth.UnitTests.Tokens;

public sealed class JwtOptionsValidatorTests
{
    private readonly JwtOptionsValidator _validator = new();

    private string[] Failures(JwtOptions options) =>
        [.. _validator.Validate(null, options).Failures ?? []];

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Validate_CompleteOptions_Succeeds()
    {
        _validator.Validate(null, TestSigningKeys.Options()).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [Trait("AC", "US-2/S4")]
    [Trait("AC", "FEAT-002/US-3/S1")]
    [Trait("AC", "FEAT-002/US-1/S4")]
    public void Validate_MissingSigningKey_FailsNamingTheKeyAndShowingNoValue(string? pem)
    {
        var options = TestSigningKeys.Options();
        options.SigningKey.PrivateKeyPem = pem;

        var failure = Failures(options).ShouldHaveSingleItem();

        failure.ShouldContain("'Jwt:SigningKey:PrivateKeyPem'");
        failure.ShouldContain("'Jwt--SigningKey--PrivateKeyPem'");
        failure.ShouldContain("Azure Key Vault");
        failure.ShouldNotContain("user-secrets");
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Validate_PublicKeyAsSigningKey_Fails()
    {
        var failure = Failures(TestSigningKeys.Options(TestSigningKeys.PublicPemOf(TestSigningKeys.ActivePrivatePem))).ShouldHaveSingleItem();

        failure.ShouldContain("'Jwt:SigningKey:PrivateKeyPem'");
        failure.ShouldNotContain("BEGIN");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void Validate_Pkcs1SigningKey_FailsNamingTheKeyAndNoKeyMaterial()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var pkcs1 = rsa.ExportRSAPrivateKeyPem();

        var failure = Failures(TestSigningKeys.Options(pkcs1)).ShouldHaveSingleItem();

        failure.ShouldContain("'Jwt:SigningKey:PrivateKeyPem'");
        failure.ShouldContain("PKCS#8");
        failure.ShouldNotContain("BEGIN");
        failure.ShouldNotContain(pkcs1.Split('\n')[1]);
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Validate_WeakSigningKey_FailsNamingTheKey()
    {
        var failure = Failures(TestSigningKeys.Options(TestSigningKeys.Generate(1024))).ShouldHaveSingleItem();

        failure.ShouldContain("'Jwt:SigningKey:PrivateKeyPem'");
        failure.ShouldContain("2048");
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Validate_GarbageSigningKey_FailureDoesNotEchoTheValue()
    {
        var options = TestSigningKeys.Options("-----BEGIN PRIVATE KEY-----\nNOT-A-REAL-KEY-SENTINEL\n-----END PRIVATE KEY-----");

        var failure = Failures(options).ShouldHaveSingleItem();

        failure.ShouldContain("'Jwt:SigningKey:PrivateKeyPem'");
        failure.ShouldNotContain("SENTINEL");
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Validate_MissingIssuerAndAudience_FailsNamingBothKeys()
    {
        var options = TestSigningKeys.Options();
        options.Issuer = null;
        options.Audience = " ";

        var failures = Failures(options);

        failures.ShouldContain(failure => failure.Contains("'Jwt:Issuer'", StringComparison.Ordinal));
        failures.ShouldContain(failure => failure.Contains("'Jwt:Audience'", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Validate_InvalidAdditionalPublicKey_FailsNamingTheKey()
    {
        var failure = Failures(TestSigningKeys.Options(null, "not a pem")).ShouldHaveSingleItem();

        failure.ShouldContain("'Jwt:AdditionalPublicKeysPem'");
        failure.ShouldNotContain("not a pem");
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Validate_AdditionalPublicKey_Succeeds()
    {
        var additional = TestSigningKeys.PublicPemOf(TestSigningKeys.RotationPrivatePem);

        _validator.Validate(null, TestSigningKeys.Options(null, additional)).Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-5/S1")]
    public void Validate_NegativeClockSkew_Fails()
    {
        var options = TestSigningKeys.Options();
        options.ClockSkew = TimeSpan.FromSeconds(-1);

        Failures(options).ShouldHaveSingleItem().ShouldContain("'Jwt:ClockSkew'");
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Validate_PrivateKeyInTheAdditionalPublicKeys_FailsWithoutEchoingIt()
    {
        var privatePem = TestSigningKeys.RotationPrivatePem;

        var failure = Failures(TestSigningKeys.Options(null, privatePem)).ShouldHaveSingleItem();

        failure.ShouldContain("'Jwt:AdditionalPublicKeysPem'");
        failure.ShouldNotContain("BEGIN");
        failure.ShouldNotContain(privatePem.Split('\n')[1]);
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Validate_PublicKeyBlockFollowedByAPrivateKeyBlock_Fails()
    {
        var mixed = TestSigningKeys.PublicPemOf(TestSigningKeys.RotationPrivatePem) + TestSigningKeys.RotationPrivatePem;

        Failures(TestSigningKeys.Options(null, mixed)).ShouldHaveSingleItem().ShouldContain("'Jwt:AdditionalPublicKeysPem'");
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Validate_Pkcs1PublicKeyInTheAdditionalPublicKeys_Succeeds()
    {
        using var rsa = System.Security.Cryptography.RSA.Create();
        rsa.ImportFromPem(TestSigningKeys.RotationPrivatePem);

        _validator.Validate(null, TestSigningKeys.Options(null, rsa.ExportRSAPublicKeyPem())).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(300, true)]
    [InlineData(301, false)]
    [InlineData(86400, false)]
    [Trait("AC", "US-5/S1")]
    public void Validate_ClockSkew_IsCappedAtFiveMinutes(int seconds, bool valid)
    {
        var options = TestSigningKeys.Options();
        options.ClockSkew = TimeSpan.FromSeconds(seconds);

        _validator.Validate(null, options).Succeeded.ShouldBe(valid);
        if (!valid)
        {
            Failures(options).ShouldHaveSingleItem().ShouldContain("'Jwt:ClockSkew'");
        }
    }
}
