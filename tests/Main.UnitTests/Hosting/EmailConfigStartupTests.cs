using AIAnimalFind.Email;
using Main.Api.Hosting;
using Main.Application.Email;
using Main.Infrastructure.Email;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Hosting;

/// <summary>
/// The e-mail configuration at start-up (FEAT-011 T9): in Production a missing ACS endpoint stops the start naming only the key, Pickup
/// is refused outside Development, the dispatcher options are validated, and the right sender and the hosted dispatcher are registered.
/// </summary>
public sealed class EmailConfigStartupTests
{
    private const string AcsEndpoint = "https://acs-example.europe.communication.azure.com/";

    private static readonly (string Key, string? Value)[] _validAcs =
    [
        ("Email:Provider", "Acs"),
        ("Email:AcsEndpoint", AcsEndpoint),
        ("Email:SenderAddress", "DoNotReply@0a0a0a0a.azurecomm.net"),
        ("Email:WebBaseUrl", "https://aianimalfind.example"),
    ];

    private static ServiceProvider Build(IHostEnvironment environment, params (string Key, string? Value)[] overrides)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(environment);
        services.AddMainApi(TestConfiguration.Build(overrides), environment);
        return services.BuildServiceProvider();
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Security")]
    public void Production_AcsWithoutAnEndpoint_FailsStart_NamingOnlyTheKey()
    {
        using var provider = Build(TestHostEnvironment.Production(), _validAcs.Where(pair => pair.Key != "Email:AcsEndpoint").ToArray());

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        failure.Failures.ShouldBe(["Email:AcsEndpoint is required."]);
        StartupFailureReporter.TryDescribe(failure, out var message).ShouldBeTrue();
        message.ShouldBe("Email:AcsEndpoint is required.");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Security")]
    public void Production_WithNoEmailSettingsAtAll_FailsStart_NamingEachMissingKey()
    {
        using var provider = Build(
            TestHostEnvironment.Production(),
            ("Email:Provider", null),
            ("Email:SenderAddress", null),
            ("Email:WebBaseUrl", null));

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        failure.Failures.Count().ShouldBe(3);
        failure.Failures.ShouldContain(text => text.StartsWith("Email:Provider", StringComparison.Ordinal));
        failure.Failures.ShouldContain(text => text.StartsWith("Email:SenderAddress", StringComparison.Ordinal));
        failure.Failures.ShouldContain(text => text.StartsWith("Email:WebBaseUrl", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Security")]
    public void Production_PickupIsRefused()
    {
        using var provider = Build(TestHostEnvironment.Production(), ("Email:Provider", "Pickup"), ("Email:WebBaseUrl", "https://aianimalfind.example"));

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        failure.Failures.ShouldBe(["Email:Provider must be Acs outside Development."]);
    }

    [Theory]
    [Trait("AC", "FEAT-011/NFR-Security")]
    [InlineData("https://evil.example.org/")]
    [InlineData("https://acs-example.europe.communication.azure.com/?key=hunter2-super-secret")]
    [InlineData("https://user:hunter2-super-secret@acs-example.europe.communication.azure.com/")]
    public void Production_AnEndpointThatIsNotAnAcsOrCarriesACredential_FailsStart_AndNeverPrintsTheValue(string endpoint)
    {
        using var provider = Build(TestHostEnvironment.Production(), [.. _validAcs.Where(pair => pair.Key != "Email:AcsEndpoint"), ("Email:AcsEndpoint", endpoint)]);

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        failure.Failures.ShouldHaveSingleItem().ShouldStartWith("Email:AcsEndpoint");
        failure.Failures.ShouldAllBe(text => !text.Contains("hunter2") && !text.Contains("evil"));
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Security")]
    public void Production_AValidAcsConfiguration_Passes_AndResolvesTheAcsSender()
    {
        using var provider = Build(TestHostEnvironment.Production(), _validAcs);

        Should.NotThrow(provider.EnsureOptionsAreValid);
        provider.GetRequiredService<IEmailSender>().ShouldBeOfType<AcsEmailSender>();
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Security")]
    public void Development_Pickup_Passes_AndResolvesThePickupSender_WithoutAnyAzureSetting()
    {
        using var provider = Build(TestHostEnvironment.Development());

        Should.NotThrow(provider.EnsureOptionsAreValid);
        provider.GetRequiredService<IEmailSender>().ShouldBeOfType<PickupDirectoryEmailSender>();
    }

    [Theory]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    [InlineData("Email:MaxPerMinute", "0", "Email:MaxPerMinute must be between 1 and 1000.")]
    [InlineData("Email:MaxPerHour", "0", "Email:MaxPerHour must be between 1 and 10000.")]
    [InlineData("Email:LeaseDuration", "00:00:05", "Email:LeaseDuration must be longer than the longest pass (10 minutes) and at most 2 hours.")]
    [InlineData("Email:LeaseDuration", "00:10:00", "Email:LeaseDuration must be longer than the longest pass (10 minutes) and at most 2 hours.")]
    public void DispatcherOptions_AreValidatedOnStart(string key, string value, string expected)
    {
        using var provider = Build(TestHostEnvironment.Development(), (key, value));

        var failure = Should.Throw<OptionsValidationException>(provider.EnsureOptionsAreValid);

        failure.Failures.ShouldBe([expected]);
    }

    [Fact]
    [Trait("AC", "FEAT-012/NFR-Budget")]
    public void MainsSendBudget_IsFourPerMinuteAndEightPerHour_FromTheShippedSettings_AndTheSharedDefaultIsTheSafeMinimum()
    {
        using var provider = Build(TestHostEnvironment.Development());
        var budget = provider.GetRequiredService<IOptions<EmailSendBudgetOptions>>().Value;

        budget.MaxPerMinute.ShouldBe(1, "without a setting the shared default is the safe minimum");
        budget.MaxPerHour.ShouldBe(2);

        using var shipped = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "appsettings.json")));
        var email = shipped.RootElement.GetProperty("Email");
        email.GetProperty("MaxPerMinute").GetInt32().ShouldBe(4);
        email.GetProperty("MaxPerHour").GetInt32().ShouldBe(8);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-NoIdleDb")]
    public void TheDispatcher_IsHosted_AndTheSignalAndPassAreRegistered()
    {
        using var provider = Build(TestHostEnvironment.Development());
        using var scope = provider.CreateScope();

        provider.GetServices<IHostedService>().OfType<EmailDispatcher>().ShouldHaveSingleItem();
        provider.GetRequiredService<IEmailDispatchSignal>().ShouldBeSameAs(provider.GetRequiredService<EmailDispatchSignal>());
        scope.ServiceProvider.GetRequiredService<IEmailDispatchPass>().ShouldBeOfType<EmailDispatchService>();
        provider.GetServices<IHostedService>().OfType<Main.Infrastructure.ContactRequests.ContactRequestExpiryWorker>().ShouldHaveSingleItem();
        provider.GetRequiredService<Main.Application.ContactRequests.Expiry.IContactRequestExpirySignal>().ShouldBeSameAs(provider.GetRequiredService<Main.Infrastructure.ContactRequests.ContactRequestExpirySignal>());
        scope.ServiceProvider.GetRequiredService<Main.Application.ContactRequests.Expiry.IContactRequestExpiryPass>().ShouldBeOfType<Main.Application.ContactRequests.Expiry.ContactRequestExpiryService>();
        provider.GetRequiredService<EmailSendThrottle>().ShouldBeSameAs(provider.GetRequiredService<EmailSendThrottle>());
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-NoIdleDb")]
    public void BuildingTheProvider_OpensNoConnection_ForTheEmailServices()
    {
        using var provider = Build(TestHostEnvironment.Development());
        using var scope = provider.CreateScope();

        // Resolving the whole e-mail graph neither connects to the database nor to Azure.
        scope.ServiceProvider.GetRequiredService<IEmailOutboxStore>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<IEmailAddressLookup>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<IEmailContextLookup>().ShouldBeOfType<EfEmailContextLookup>();
        scope.ServiceProvider.GetRequiredService<IEmailOutboxWriter>().ShouldBeOfType<EfEmailOutboxWriter>();
    }
}
