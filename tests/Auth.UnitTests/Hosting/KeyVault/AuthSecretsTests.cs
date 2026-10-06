using Auth.Api.Hosting.KeyVault;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Tokens;

namespace Auth.UnitTests.Hosting.KeyVault;

public sealed class AuthSecretsTests
{
    [Fact]
    [Trait("AC", "FEAT-002/US-1/S2")]
    public void ConfigurationKeys_AreTheTwoOptionsConstantsWithoutDuplicates()
    {
        AuthSecrets.ConfigurationKeys.ShouldBe(
            [JwtOptions.PrivateKeyPemKey, AuthDatabaseOptions.ConnectionStringKey],
            ignoreOrder: true);
        AuthSecrets.ConfigurationKeys.Distinct(StringComparer.OrdinalIgnoreCase).Count().ShouldBe(AuthSecrets.ConfigurationKeys.Count);
    }
}
