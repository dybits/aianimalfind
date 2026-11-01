using System.Text.Json;
using AIAnimalFind.Email;
using Auth.Api.Hosting;
using Auth.Api.Hosting.KeyVault;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The composition and start-up configuration of the deletion confirmation e-mail (FEAT-012 T8): in-memory configuration only, nothing is
/// started, no connection is opened, no Key Vault and no ACS is touched. Every invalid key fails naming the key only.
/// </summary>
public sealed class DeletionConfirmationStartupTests
{
    private const string AcsEndpoint = "https://acs-aianimalfind.europe.communication.azure.com/";

    private static readonly (string Key, string? Value)[] _validAcs =
    [
        ("Email:Provider", "Acs"),
        ("Email:AcsEndpoint", AcsEndpoint),
        ("Email:SenderAddress", "DoNotReply@0a0a0a0a.azurecomm.net"),
        ("Email:WebBaseUrl", "https://aianimalfind.example"),
    ];

    private static Dictionary<string, string?> Overrides(params (string Key, string? Value)[] pairs) =>
        pairs.ToDictionary(pair => pair.Key, pair => pair.Value);

    private static ServiceProvider Build(IHostEnvironment environment, params (string Key, string? Value)[] overrides)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthApi(TestConfiguration.Build(Overrides(overrides)), environment);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static void Validate(ServiceProvider provider) => provider.GetRequiredService<IStartupValidator>().Validate();

    private static DirectoryInfo Repository()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
        {
            directory = directory.Parent;
        }

        return directory ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static JsonElement ShippedSettings(string file)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repository().FullName, "src", "Services", "Auth", "Auth.Api", file)));
        return document.RootElement.Clone();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public void Development_Pickup_Validates_AndResolvesThePickupSender_WithoutAnyAzureSetting()
    {
        using var provider = Build(TestHostEnvironment.Development());

        Should.NotThrow(() => Validate(provider));
        provider.GetRequiredService<IEmailSender>().ShouldBeOfType<PickupDirectoryEmailSender>();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public void Production_AValidAcsConfiguration_Validates_AndResolvesTheAcsSender()
    {
        using var provider = Build(TestHostEnvironment.Production(), _validAcs);

        Should.NotThrow(() => Validate(provider));
        provider.GetRequiredService<IEmailSender>().ShouldBeOfType<AcsEmailSender>();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public void Production_PickupIsRefused_NamingOnlyTheKey()
    {
        using var provider = Build(TestHostEnvironment.Production(), ("Email:Provider", "Pickup"));

        var failure = Should.Throw<OptionsValidationException>(() => Validate(provider));

        failure.Failures.ShouldContain("Email:Provider must be Acs outside Development.");
        failure.Message.ShouldNotContain("aianimalfind.example");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public void Production_AcsWithoutAnEndpoint_FailsStart_NamingOnlyTheKey()
    {
        using var provider = Build(TestHostEnvironment.Production(), _validAcs.Where(pair => pair.Key != "Email:AcsEndpoint").ToArray());

        var failure = Should.Throw<OptionsValidationException>(() => Validate(provider));

        failure.Failures.ShouldBe(["Email:AcsEndpoint is required."]);
    }

    [Theory]
    [Trait("AC", "FEAT-012/US-1/S6")]
    [InlineData("Email:MaxPerMinute", "0", "Email:MaxPerMinute must be between 1 and 1000.")]
    [InlineData("Email:MaxPerHour", "0", "Email:MaxPerHour must be between 1 and 10000.")]
    [InlineData("DeletionConfirmation:SendWindow", "1.00:00:01", "DeletionConfirmation:SendWindow must be positive and at most 24 hours.")]
    [InlineData("DeletionConfirmation:MaxWaitForErasure", "31.00:00:00", "DeletionConfirmation:MaxWaitForErasure must be positive and at most 30 days.")]
    [InlineData("DeletionConfirmation:LeaseDuration", "00:10:00", "DeletionConfirmation:LeaseDuration must be longer than the longest pass (10 minutes) and at most 2 hours.")]
    [InlineData("DeletionConfirmation:WarnDueAfter", "00:00:00", "DeletionConfirmation:WarnDueAfter must be positive.")]
    public void InvalidSettings_FailTheStart_NamingOnlyTheKey(string key, string value, string expected)
    {
        using var provider = Build(TestHostEnvironment.Development(), (key, value));

        var failure = Should.Throw<OptionsValidationException>(() => Validate(provider));

        failure.Failures.ShouldBe([expected]);
    }

    [Fact]
    [Trait("AC", "FEAT-013/BR-3")]
    public void PerAccountVerificationCap_AboveTheProcessEmailBudget_FailsTheStart_NamingOnlyTheKeys()
    {
        using var provider = Build(TestHostEnvironment.Development(), ("EmailVerification:MaxPerHour", "3"));

        var failure = Should.Throw<OptionsValidationException>(() => Validate(provider));

        failure.Failures.ShouldBe(["EmailVerification:MaxPerHour must not exceed Email:MaxPerHour."]);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public void AuthsSendBudget_IsOnePerMinuteAndTwoPerHour()
    {
        using var provider = Build(TestHostEnvironment.Development());
        var budget = provider.GetRequiredService<IOptions<EmailSendBudgetOptions>>().Value;

        budget.MaxPerMinute.ShouldBe(1);
        budget.MaxPerHour.ShouldBe(2);
        provider.GetRequiredService<EmailSendThrottle>().Allowance(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero)).ShouldBe(1);
        provider.GetRequiredService<EmailSendThrottle>().ShouldBeSameAs(provider.GetRequiredService<EmailSendThrottle>());
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public void TheShippedSettings_GiveAuthOnePerMinuteAndTwoPerHour_AndMainFourAndEight()
    {
        var auth = ShippedSettings("appsettings.json").GetProperty("Email");
        auth.GetProperty("Provider").GetString().ShouldBe("Acs");
        auth.GetProperty("MaxPerMinute").GetInt32().ShouldBe(1);
        auth.GetProperty("MaxPerHour").GetInt32().ShouldBe(2);

        using var main = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repository().FullName, "src", "Services", "Main", "Main.Api", "appsettings.json")));
        var mainEmail = main.RootElement.GetProperty("Email");
        mainEmail.GetProperty("MaxPerMinute").GetInt32().ShouldBe(4);
        mainEmail.GetProperty("MaxPerHour").GetInt32().ShouldBe(8);

        // Together they are the managed-domain limit of 5 per minute and 10 per hour.
        (auth.GetProperty("MaxPerMinute").GetInt32() + mainEmail.GetProperty("MaxPerMinute").GetInt32()).ShouldBe(5);
        (auth.GetProperty("MaxPerHour").GetInt32() + mainEmail.GetProperty("MaxPerHour").GetInt32()).ShouldBe(10);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S7")]
    public void TheShippedDeletionConfirmationSettings_AreTheDesignedOnesAndValid()
    {
        var section = ShippedSettings("appsettings.json").GetProperty("DeletionConfirmation");
        var options = new DeletionConfirmationOptions
        {
            Enabled = section.GetProperty("Enabled").GetBoolean(),
            SendWindow = TimeSpan.Parse(section.GetProperty("SendWindow").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
            MaxWaitForErasure = TimeSpan.Parse(section.GetProperty("MaxWaitForErasure").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
            Backoff = [.. section.GetProperty("Backoff").EnumerateArray().Select(step => TimeSpan.Parse(step.GetString()!, System.Globalization.CultureInfo.InvariantCulture))],
            LeaseDuration = TimeSpan.Parse(section.GetProperty("LeaseDuration").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
            WarnDueAfter = TimeSpan.Parse(section.GetProperty("WarnDueAfter").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
        };

        options.Enabled.ShouldBeTrue();
        options.SendWindow.ShouldBe(TimeSpan.FromHours(24));
        options.MaxWaitForErasure.ShouldBe(TimeSpan.FromDays(30));
        options.Backoff.ShouldBe(DeletionConfirmationOptions.DefaultBackoff.ToArray());
        new DeletionConfirmationOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-012/NFR-Security")]
    public void TheShippedDevelopmentSettings_UsePickup_AndHoldNoSecretAndNoAccessKey()
    {
        var email = ShippedSettings("appsettings.Development.json").GetProperty("Email");

        email.GetProperty("Provider").GetString().ShouldBe("Pickup");
        email.EnumerateObject().Select(property => property.Name).ShouldNotContain(name => name.Contains("Key", StringComparison.OrdinalIgnoreCase) || name.Contains("Connection", StringComparison.OrdinalIgnoreCase) || name.Contains("Secret", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-012/NFR-Security")]
    public void TheEmailAndDeletionConfirmationKeys_AreNotSecrets_SoNoneIsInTheKeyVaultAllowList()
    {
        AuthSecrets.ConfigurationKeys.ShouldNotContain(key =>
            key.StartsWith("Email:", StringComparison.OrdinalIgnoreCase) || key.StartsWith("DeletionConfirmation:", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public void TheDispatcherIsHosted_AndTheStoreThePassAndTheSignalAreRegistered()
    {
        using var provider = Build(TestHostEnvironment.Development());
        using var scope = provider.CreateScope();

        provider.GetServices<IHostedService>().OfType<DeletionConfirmationDispatcher>().ShouldHaveSingleItem();
        provider.GetRequiredService<IDeletionConfirmationSignal>().ShouldBeSameAs(provider.GetRequiredService<DeletionConfirmationSignal>());
        scope.ServiceProvider.GetRequiredService<IDeletionConfirmationPass>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<IDeletionConfirmationStore>().ShouldNotBeNull();
        provider.GetServices<IHostedService>().Select(service => service.GetType().Name).ShouldContain("ErasureDeliveryRetrier");
    }

    [Fact]
    [Trait("AC", "FEAT-012/NFR-NoIdleDb")]
    public void BuildingTheProvider_OpensNoConnectionAndRunsNoDispatcher()
    {
        using var provider = Build(TestHostEnvironment.Development());
        using var scope = provider.CreateScope();

        // Resolving everything the confirmation needs only constructs objects; the hosted service is never started here.
        scope.ServiceProvider.GetRequiredService<IDeletionConfirmationPass>().ShouldNotBeNull();
        provider.GetRequiredService<IEmailSender>().ShouldNotBeNull();
    }
}
