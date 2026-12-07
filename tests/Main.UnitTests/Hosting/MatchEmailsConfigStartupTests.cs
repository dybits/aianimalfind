using Main.Api.Hosting;
using Main.Application.MatchEmails;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Hosting;

/// <summary>The <c>MatchEmails</c> section at start-up (FEAT-025 T9): defaults are valid, a bad value stops the start naming only the key, the shipped settings hold no secret.</summary>
public sealed class MatchEmailsConfigStartupTests
{
    private static ServiceProvider Build(params (string Key, string? Value)[] overrides)
    {
        var environment = TestHostEnvironment.Development();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(environment);
        services.AddMainApi(TestConfiguration.Build(overrides), environment);
        return services.BuildServiceProvider();
    }

    [Fact]
    [Trait("AC", "FEAT-025/BR-12")]
    public void Defaults_AreValid_AndAreTheAgreedOnes()
    {
        using var provider = Build();

        Should.NotThrow(provider.EnsureOptionsAreValid);
        var options = provider.GetRequiredService<IOptions<MatchEmailOptions>>().Value;
        options.StrongScorePercent.ShouldBe(70);
        options.AiDailyCapPerRecipient.ShouldBe(3);
        options.MaxMatchMailsQueuedPerHour.ShouldBe(4);
        options.CarryMaxAgeDays.ShouldBe(14);
    }

    [Theory]
    [Trait("AC", "FEAT-025/BR-12")]
    [InlineData("MatchEmails:StrongScorePercent", "20", "MatchEmails:StrongScorePercent must be between 50 and 100.")]
    [InlineData("MatchEmails:StrongScorePercent", "101", "MatchEmails:StrongScorePercent must be between 50 and 100.")]
    [InlineData("MatchEmails:AiDailyCapPerRecipient", "0", "MatchEmails:AiDailyCapPerRecipient must be between 1 and 10.")]
    [InlineData("MatchEmails:MaxMatchMailsQueuedPerHour", "9", "MatchEmails:MaxMatchMailsQueuedPerHour must be between 1 and 8.")]
    [InlineData("MatchEmails:PollInterval", "00:00:05", "MatchEmails:PollInterval must be between 30 seconds and 10 minutes.")]
    public void BadValue_FailsTheStart_NamingOnlyTheKey(string key, string value, string expected)
    {
        using var provider = Build((key, value));

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        failure.Failures.ShouldBe([expected]);
        StartupFailureReporter.TryDescribe(failure, out var message).ShouldBeTrue();
        message.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Security")]
    public void TheShippedSection_HoldsTheDefaultsOnly_AndNoSecret()
    {
        using var shipped = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "appsettings.json")));
        var section = shipped.RootElement.GetProperty("MatchEmails");

        section.GetProperty("StrongScorePercent").GetInt32().ShouldBe(70);
        section.GetProperty("AiDailyCapPerRecipient").GetInt32().ShouldBe(3);
        section.GetProperty("MaxMatchMailsQueuedPerHour").GetInt32().ShouldBe(4);
        section.EnumerateObject().Select(property => property.Name).ShouldAllBe(name => !name.Contains("Key", StringComparison.OrdinalIgnoreCase) && !name.Contains("Secret", StringComparison.OrdinalIgnoreCase) && !name.Contains("Password", StringComparison.OrdinalIgnoreCase));
    }
}
