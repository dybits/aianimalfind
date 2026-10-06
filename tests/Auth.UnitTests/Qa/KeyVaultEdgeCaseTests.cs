using Auth.Api.Hosting.KeyVault;
using Auth.Infrastructure.Tokens;

namespace Auth.UnitTests.Qa;

/// <summary>
/// QA edge cases for FEAT-002 (iteration 1): hostile or oversized values in the two inputs that come from outside the
/// process, the vault URI and the PEM of the signing key. They must end in a value-free rejection, never in an
/// unhandled exception that could print the value.
/// </summary>
public sealed class KeyVaultEdgeCaseTests
{
    private const string Sentinel = "SENTINEL-NOT-A-REAL-VALUE";

    [Theory]
    [InlineData("https://kv-example.vаult.azure.net/")] // Cyrillic "a" in "vault"
    [InlineData("https://kv-example.vault.azure.net./")] // trailing dot (absolute DNS name)
    [InlineData("https://evil.example\\@kv-example.vault.azure.net/")] // backslash userinfo trick
    [InlineData("https://kv-example.vault.azure.net/\r\nX-Injected: 1")] // header-injection attempt
    [InlineData("https://kv-example.vault.azure.net/\0")] // NUL
    [InlineData("https://kv-example.vault.azure.net%2f@evil.example/")] // encoded slash before an @
    [InlineData("HTTPS://kv-example.vault.azure.net:/x")] // empty port plus a path
    [Trait("AC", "FEAT-002/US-1/S3")]
    public void Validate_HostileUri_IsRejectedWithTheFixedMessage(string value)
    {
        var exception = Should.Throw<KeyVaultStartupException>(() => KeyVaultUriValidator.Validate(value));

        exception.Message.ShouldBe(KeyVaultUriValidator.InvalidMessage);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S3")]
    public void Validate_VeryLongUri_IsRejectedWithoutAnyOtherException()
    {
        var value = "https://kv-example.vault.azure.net/" + new string('a', 100_000);

        var exception = Should.Throw<KeyVaultStartupException>(() => KeyVaultUriValidator.Validate(value));

        exception.Message.ShouldBe(KeyVaultUriValidator.InvalidMessage);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void TryImportPrivateKey_TwoMegabytesInsideOnePrivateKeyBlock_IsRejectedWithoutEchoingIt()
    {
        var pem = "-----BEGIN PRIVATE KEY-----\n" + new string('A', 2_000_000) + "\n-----END PRIVATE KEY-----";

        using var rsa = SigningKeyPem.TryImportPrivateKey(pem, out var problem);

        rsa.ShouldBeNull();
        problem.ShouldNotBeNullOrWhiteSpace();
        problem.ShouldNotContain("AAAA");
    }

    [Theory]
    [InlineData("﻿-----BEGIN PRIVATE KEY-----\nQUJDRA==\n-----END PRIVATE KEY-----")] // byte-order mark in front
    [InlineData("-----BEGIN PRIVATE KEY-----\n​" + Sentinel + "​\n-----END PRIVATE KEY-----")] // zero-width spaces
    [InlineData("-----BEGIN PRIVATE KEY-----\näöü-中文-" + Sentinel + "\n-----END PRIVATE KEY-----")] // non-ASCII body
    [InlineData("-----BEGIN PRIVATE KEY-----\0\n-----END PRIVATE KEY-----")] // NUL
    [Trait("AC", "FEAT-002/US-1/S7")]
    public void TryImportPrivateKey_UnicodeOrControlCharacters_IsRejectedWithoutEchoingTheValue(string pem)
    {
        using var rsa = SigningKeyPem.TryImportPrivateKey(pem, out var problem);

        rsa.ShouldBeNull();
        problem.ShouldNotBeNullOrWhiteSpace();
        problem.ShouldNotContain(Sentinel);
        problem.ShouldNotContain("QUJD");
    }
}
