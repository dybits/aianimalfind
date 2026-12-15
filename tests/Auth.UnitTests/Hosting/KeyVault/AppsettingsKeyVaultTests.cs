using Auth.Api.Hosting.KeyVault;
using Microsoft.Extensions.Configuration;

namespace Auth.UnitTests.Hosting.KeyVault;

/// <summary>Only the committed settings files (copied next to the test assembly) are read; no environment, no vault.</summary>
public sealed class AppsettingsKeyVaultTests
{
    private static IConfigurationRoot Load(string file) =>
        new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile(file, optional: false)
            .Build();

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S3")]
    public void Appsettings_Base_HasNoVaultUri()
    {
        Load("appsettings.json")["KeyVault:Uri"].ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S3")]
    public void AppsettingsDevelopment_HasAVaultUriThatPassesTheValidator()
    {
        var value = Load("appsettings.Development.json")["KeyVault:Uri"];

        KeyVaultUriValidator.Validate(value).Host.ShouldBe("kv-aianimalfind-dev-sdc3.vault.azure.net");
    }

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Development.json")]
    [Trait("AC", "FEAT-002/US-1/S6")]
    public void CommittedSettings_HoldNoSecretKey(string file)
    {
        var configuration = Load(file);

        foreach (var key in AuthSecrets.ConfigurationKeys)
        {
            configuration.GetSection(key).Exists().ShouldBeFalse($"{key} must come only from Key Vault, not from {file}");
            configuration[key].ShouldBeNull();
        }
    }
}
