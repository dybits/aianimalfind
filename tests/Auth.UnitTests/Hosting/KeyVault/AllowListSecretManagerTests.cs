using Auth.Api.Hosting.KeyVault;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Time.Testing;

namespace Auth.UnitTests.Hosting.KeyVault;

/// <summary>Secret properties are built in memory (no network). Values in these tests are placeholders.</summary>
public sealed class AllowListSecretManagerTests
{
    private static readonly DateTimeOffset _now = new(2026, 10, 5, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(_now);

    private AllowListSecretManager Manager() => new(AuthSecrets.ConfigurationKeys, _time);

    private static SecretProperties Secret(string name, bool? enabled = true, DateTimeOffset? notBefore = null, DateTimeOffset? expiresOn = null) =>
        new(name) { Enabled = enabled, NotBefore = notBefore, ExpiresOn = expiresOn };

    [Theory]
    [InlineData("Jwt--SigningKey--PrivateKeyPem")]
    [InlineData("ConnectionStrings--AuthDb")]
    [Trait("AC", "FEAT-002/US-1/S2")]
    public void Load_AllowedAndEnabled_IsLoaded(string name)
    {
        Manager().Load(Secret(name)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("jwt--signingkey--privatekeypem")]
    [InlineData("CONNECTIONSTRINGS--AUTHDB")]
    [Trait("AC", "FEAT-002/US-1/S2")]
    public void Load_NameMatchIsCaseInsensitive(string name)
    {
        Manager().Load(Secret(name)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("ForwardedHeaders--KnownIPNetworks--0")]
    [InlineData("Logging--LogLevel--Default")]
    [InlineData("Jwt--Issuer")]
    [InlineData("Jwt--SigningKey--PrivateKeyPem2")]
    [Trait("AC", "FEAT-002/US-1/S2")]
    public void Load_NameOutsideTheAllowList_IsSkipped(string name)
    {
        Manager().Load(Secret(name)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    [Trait("AC", "FEAT-002/US-1/S4")]
    public void Load_DisabledOrWithoutEnabledFlag_IsSkipped(bool? enabled)
    {
        Manager().Load(Secret("Jwt--SigningKey--PrivateKeyPem", enabled)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S4")]
    public void Load_Expired_IsSkipped()
    {
        Manager().Load(Secret("ConnectionStrings--AuthDb", expiresOn: _now.AddSeconds(-1))).ShouldBeFalse();
        Manager().Load(Secret("ConnectionStrings--AuthDb", expiresOn: _now)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S4")]
    public void Load_NotYetValid_IsSkippedUntilItsStart()
    {
        var manager = Manager();
        var secret = Secret("ConnectionStrings--AuthDb", notBefore: _now.AddMinutes(5));

        manager.Load(secret).ShouldBeFalse();

        _time.Advance(TimeSpan.FromMinutes(5));
        manager.Load(secret).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S4")]
    public void Load_InsideItsValidityWindow_IsLoaded()
    {
        Manager().Load(Secret("ConnectionStrings--AuthDb", notBefore: _now.AddDays(-1), expiresOn: _now.AddDays(1))).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S2")]
    public void GetKey_MapsTheHyphenSeparatorToAColonAndRecordsTheKey()
    {
        var manager = Manager();

        var key = manager.GetKey(new KeyVaultSecret("Jwt--SigningKey--PrivateKeyPem", "placeholder"));

        key.ShouldBe("Jwt:SigningKey:PrivateKeyPem");
        manager.LoadedKeys.ShouldBe(["Jwt:SigningKey:PrivateKeyPem"]);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S8")]
    public void LoadedKeys_AreDistinctNamesInLoadOrder_AndNeverValues()
    {
        var manager = Manager();

        manager.GetKey(new KeyVaultSecret("ConnectionStrings--AuthDb", "VALUE-SENTINEL-1"));
        manager.GetKey(new KeyVaultSecret("Jwt--SigningKey--PrivateKeyPem", "VALUE-SENTINEL-2"));
        manager.GetKey(new KeyVaultSecret("ConnectionStrings--AuthDb", "VALUE-SENTINEL-1"));

        manager.LoadedKeys.ShouldBe(["ConnectionStrings:AuthDb", "Jwt:SigningKey:PrivateKeyPem"]);
        manager.LoadedKeys.ShouldNotContain(key => key.Contains("SENTINEL", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S8")]
    public void LoadedKeys_IsASnapshot()
    {
        var manager = Manager();
        var before = manager.LoadedKeys;

        manager.GetKey(new KeyVaultSecret("ConnectionStrings--AuthDb", "placeholder"));

        before.ShouldBeEmpty();
        manager.LoadedKeys.Count.ShouldBe(1);
    }
}
