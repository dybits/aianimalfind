using Auth.Api.Hosting.KeyVault;

namespace Auth.UnitTests.Hosting.KeyVault;

public sealed class KeyVaultUriValidatorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("AC", "FEAT-002/US-1/S3")]
    public void Validate_Missing_FailsNamingTheKey(string? value)
    {
        var exception = Should.Throw<KeyVaultStartupException>(() => KeyVaultUriValidator.Validate(value));

        exception.Message.ShouldContain("'KeyVault:Uri'");
        exception.Message.ShouldContain("KeyVault__Uri");
        exception.Message.ShouldStartWith("Missing required configuration");
    }

    [Theory]
    [InlineData("http://kv-example.vault.azure.net/")]
    [InlineData("https://evil.example/")]
    [InlineData("https://vault.azure.net.evil.example/")]
    [InlineData("https://kv-example.vault.azure.net.evil.example/")]
    [InlineData("https://.vault.azure.net/")]
    [InlineData("https://vault.azure.net/")]
    [InlineData("https://kv-example.vault.azure.net/?x=1")]
    [InlineData("https://kv-example.vault.azure.net/#fragment")]
    [InlineData("https://user:pass@kv-example.vault.azure.net/")]
    [InlineData("https://user@kv-example.vault.azure.net/")]
    [InlineData("https://kv-example.vault.azure.net/secrets")]
    [InlineData("https://kv-example.vault.azure.net/secrets/Jwt--SigningKey--PrivateKeyPem")]
    [InlineData("https://kv-example.vault.azure.net:8443/")]
    [InlineData("https://kv-example.vault.azure.net:80/")]
    [InlineData("kv-example.vault.azure.net")]
    [InlineData("/relative/path")]
    [InlineData("not a uri")]
    [Trait("AC", "FEAT-002/US-1/S3")]
    public void Validate_Invalid_FailsNamingTheKeyAndNeverEchoesTheValue(string value)
    {
        var exception = Should.Throw<KeyVaultStartupException>(() => KeyVaultUriValidator.Validate(value));

        exception.Message.ShouldContain("'KeyVault:Uri'");
        exception.Message.ShouldContain("https://<name>.vault.azure.net/");
        exception.Message.ShouldNotContain(value);
        exception.InnerException.ShouldBeNull();
    }

    [Theory]
    [InlineData("https://kv-example.vault.azure.net/")]
    [InlineData("https://kv-example.vault.azure.net")]
    [InlineData("https://KV-EXAMPLE.VAULT.AZURE.NET/")]
    [InlineData("https://kv-example.vault.azure.net:443/")]
    [Trait("AC", "FEAT-002/US-1/S3")]
    public void Validate_VaultUri_IsAccepted(string value)
    {
        var uri = KeyVaultUriValidator.Validate(value);

        uri.Host.ShouldBe("kv-example.vault.azure.net");
    }
}
