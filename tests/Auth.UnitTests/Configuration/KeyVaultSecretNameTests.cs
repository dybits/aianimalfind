using Auth.Infrastructure.Configuration;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Tokens;

namespace Auth.UnitTests.Configuration;

public sealed class KeyVaultSecretNameTests
{
    [Theory]
    [InlineData("Jwt:SigningKey:PrivateKeyPem", "Jwt--SigningKey--PrivateKeyPem")]
    [InlineData("ConnectionStrings:AuthDb", "ConnectionStrings--AuthDb")]
    [InlineData("Authentication:Google:ClientSecret", "Authentication--Google--ClientSecret")]
    [InlineData("NoSeparator", "NoSeparator")]
    [Trait("AC", "FEAT-002/US-1/S2")]
    public void FromConfigurationKey_ReplacesEveryColonWithTwoHyphens(string key, string expected)
    {
        KeyVaultSecretName.FromConfigurationKey(key).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S2")]
    public void FromConfigurationKey_ProductionKeyConstants_GiveTheDocumentedSecretNames()
    {
        KeyVaultSecretName.FromConfigurationKey(JwtOptions.PrivateKeyPemKey).ShouldBe("Jwt--SigningKey--PrivateKeyPem");
        KeyVaultSecretName.FromConfigurationKey(AuthDatabaseOptions.ConnectionStringKey).ShouldBe("ConnectionStrings--AuthDb");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void FromConfigurationKey_NullOrEmpty_Throws(string? key)
    {
        Should.Throw<ArgumentException>(() => KeyVaultSecretName.FromConfigurationKey(key!));
    }
}
