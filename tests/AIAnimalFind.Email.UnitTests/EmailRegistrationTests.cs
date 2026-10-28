using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace AIAnimalFind.Email.UnitTests;

/// <summary>The registration of the block (FEAT-011 T3/T5): provider choice, validation on start, and no credential use at registration.</summary>
public sealed class EmailRegistrationTests
{
    private static ServiceProvider Build(string environment, Mock<TokenCredential> credential, params (string Key, string? Value)[] values)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => pair.Value))
            .Build();
        var host = new Mock<IHostEnvironment>();
        host.SetupGet(h => h.EnvironmentName).Returns(environment);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEmailSender(configuration, credential.Object, host.Object);
        return services.BuildServiceProvider();
    }

    private static (string, string?)[] Acs() =>
    [
        ("Email:Provider", "Acs"),
        ("Email:AcsEndpoint", "https://acs-example.europe.communication.azure.com/"),
        ("Email:SenderAddress", "DoNotReply@0a0a.azurecomm.net"),
        ("Email:WebBaseUrl", "https://aianimalfind.example"),
    ];

    [Fact]
    public void Acs_ResolvesTheAcsSender_WithoutTouchingTheCredential()
    {
        var credential = new Mock<TokenCredential>(MockBehavior.Strict);
        using var provider = Build("Production", credential, Acs());

        provider.GetRequiredService<IEmailSender>().ShouldBeOfType<AcsEmailSender>();
        _ = provider.GetRequiredService<IOptions<EmailSenderOptions>>().Value;
        credential.VerifyNoOtherCalls();
    }

    [Fact]
    public void Pickup_InDevelopment_ResolvesThePickupSender()
    {
        var credential = new Mock<TokenCredential>(MockBehavior.Strict);
        using var provider = Build(
            "Development",
            credential,
            ("Email:Provider", "Pickup"),
            ("Email:SenderAddress", "DoNotReply@aianimalfind.example"),
            ("Email:WebBaseUrl", "http://localhost:5200"));

        provider.GetRequiredService<IEmailSender>().ShouldBeOfType<PickupDirectoryEmailSender>();
        credential.VerifyNoOtherCalls();
    }

    [Fact]
    public void Pickup_InProduction_FailsOptionsValidation_NamingOnlyTheKey()
    {
        using var provider = Build(
            "Production",
            new Mock<TokenCredential>(),
            ("Email:Provider", "Pickup"),
            ("Email:SenderAddress", "DoNotReply@aianimalfind.example"),
            ("Email:WebBaseUrl", "https://aianimalfind.example"));

        var failure = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<EmailSenderOptions>>().Value);

        failure.Failures.ShouldBe([$"{EmailSenderOptions.ProviderKey} must be Acs outside Development."]);
    }

    [Fact]
    public void Acs_WithoutEndpoint_FailsOptionsValidation_NamingOnlyTheKey()
    {
        using var provider = Build(
            "Production",
            new Mock<TokenCredential>(),
            Acs().Where(pair => pair.Item1 != "Email:AcsEndpoint").ToArray());

        var failure = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<EmailSenderOptions>>().Value);

        failure.Failures.ShouldBe([$"{EmailSenderOptions.AcsEndpointKey} is required."]);
    }

    [Fact]
    public void ClientOptions_AreBounded_AndDoNotLogContent()
    {
        var options = EmailServiceCollectionExtensions.ClientOptions();

        options.Retry.MaxRetries.ShouldBe(EmailServiceCollectionExtensions.MaxRetries);
        options.Retry.NetworkTimeout.ShouldBe(EmailServiceCollectionExtensions.NetworkTimeout);
        options.Diagnostics.IsLoggingContentEnabled.ShouldBeFalse();
    }

    [Fact]
    public void PermanentFailureCodes_AreValidated()
    {
        var host = new Mock<IHostEnvironment>();
        host.SetupGet(h => h.EnvironmentName).Returns("Production");
        var options = new EmailSenderOptions
        {
            Provider = "Acs",
            AcsEndpoint = "https://acs-example.europe.communication.azure.com/",
            SenderAddress = "DoNotReply@0a0a.azurecomm.net",
            WebBaseUrl = "https://aianimalfind.example",
            PermanentFailureCodes = ["Good", "bad code"],
        };

        var result = new EmailSenderOptionsValidator(host.Object).Validate(null, options);

        result.Failures.ShouldHaveSingleItem().ShouldStartWith(EmailSenderOptions.PermanentFailureCodesKey);
    }
}
