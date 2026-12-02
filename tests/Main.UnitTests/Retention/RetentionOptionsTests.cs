using Main.Application.Listings.Retention;
using Microsoft.Extensions.Configuration;

namespace Main.UnitTests.Retention;

/// <summary>The <c>Retention</c> options (FEAT-028): defaults, the shipped appsettings, validation that names only the key.</summary>
public sealed class RetentionOptionsTests
{
    private static string[] Failures(RetentionOptions options) => new RetentionOptionsValidator().Validate(null, options).Failures?.ToArray() ?? [];

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Config")]
    public void Defaults_AreValid_AndMatchTheDesign()
    {
        var options = new RetentionOptions();

        new RetentionOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
        options.Enabled.ShouldBeTrue();
        options.StartDelay.ShouldBe(TimeSpan.FromSeconds(30));
        options.PassInterval.ShouldBe(TimeSpan.FromHours(1));
        options.MaxPurgesPerPass.ShouldBe(200);
        options.MaxPassDuration.ShouldBe(TimeSpan.FromMinutes(4));
        options.CreationLedgerKeep.ShouldBe(TimeSpan.FromHours(48));
        options.MaxWarningsQueuedPerPass.ShouldBe(200);
        options.LegacyFloor.ShouldBe(TimeSpan.FromDays(30));
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Config")]
    public void ShippedAppsettings_BindToTheDefaults()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Services", "Main", "Main.Api", "appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(path), optional: false).Build();

        var options = new RetentionOptions();
        configuration.GetSection(RetentionOptions.SectionName).Bind(options);

        new RetentionOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
        options.StartDelay.ShouldBe(new RetentionOptions().StartDelay);
        options.PassInterval.ShouldBe(new RetentionOptions().PassInterval);
        options.MaxPurgesPerPass.ShouldBe(new RetentionOptions().MaxPurgesPerPass);
        options.MaxPassDuration.ShouldBe(new RetentionOptions().MaxPassDuration);
        options.CreationLedgerKeep.ShouldBe(new RetentionOptions().CreationLedgerKeep);
        options.MaxWarningsQueuedPerPass.ShouldBe(new RetentionOptions().MaxWarningsQueuedPerPass);
        options.LegacyFloor.ShouldBe(new RetentionOptions().LegacyFloor);
    }

    [Theory]
    [Trait("AC", "FEAT-028/NFR-Config")]
    [InlineData("StartDelay", "-00:00:01", RetentionOptions.StartDelayKey)]
    [InlineData("StartDelay", "02:00:00", RetentionOptions.StartDelayKey)]
    [InlineData("PassInterval", "00:00:10", RetentionOptions.PassIntervalKey)]
    [InlineData("PassInterval", "2.00:00:00", RetentionOptions.PassIntervalKey)]
    [InlineData("MaxPurgesPerPass", "0", RetentionOptions.MaxPurgesPerPassKey)]
    [InlineData("MaxPurgesPerPass", "10001", RetentionOptions.MaxPurgesPerPassKey)]
    [InlineData("MaxPassDuration", "00:00:01", RetentionOptions.MaxPassDurationKey)]
    [InlineData("MaxPassDuration", "01:00:00", RetentionOptions.MaxPassDurationKey)]
    [InlineData("MaxWarningsQueuedPerPass", "0", RetentionOptions.MaxWarningsQueuedPerPassKey)]
    [InlineData("LegacyFloor", "3.00:00:00", RetentionOptions.LegacyFloorKey)]
    [InlineData("LegacyFloor", "400.00:00:00", RetentionOptions.LegacyFloorKey)]
    [InlineData("CreationLedgerKeep", "12:00:00", RetentionOptions.CreationLedgerKeepKey)]
    [InlineData("CreationLedgerKeep", "60.00:00:00", RetentionOptions.CreationLedgerKeepKey)]
    public void BadValue_FailsNamingOnlyTheKey_NeverTheValue(string property, string value, string key)
    {
        var options = new RetentionOptions();
        var values = new Dictionary<string, string?> { [property] = value };
        new ConfigurationBuilder().AddInMemoryCollection(values).Build().Bind(options);

        var failures = Failures(options);

        failures.ShouldHaveSingleItem().ShouldStartWith(key);
        failures[0].ShouldNotContain($"{key} = ", Case.Insensitive);
        failures[0].ShouldNotContain($"was {value}", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Config")]
    public void LedgerKeep_MustCoverTheDailyWindowOfTheQuota()
    {
        Failures(new RetentionOptions { CreationLedgerKeep = TimeSpan.FromHours(24) }).ShouldHaveSingleItem().ShouldStartWith(RetentionOptions.CreationLedgerKeepKey);
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Config")]
    public void Options_ContainNoSecretLikeMember()
    {
        typeof(RetentionOptions).GetProperties().Select(p => p.Name)
            .ShouldNotContain(name => name.Contains("Key", StringComparison.OrdinalIgnoreCase) || name.Contains("Password", StringComparison.OrdinalIgnoreCase) || name.Contains("Secret", StringComparison.OrdinalIgnoreCase) || name.Contains("Connection", StringComparison.OrdinalIgnoreCase));
    }
}
