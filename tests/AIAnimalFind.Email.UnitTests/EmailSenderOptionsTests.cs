using Microsoft.Extensions.Hosting;
using Moq;

namespace AIAnimalFind.Email.UnitTests;

/// <summary>The start-up guards of the e-mail options (FEAT-011 T3): every rule, and every message names the key only, never the value.</summary>
public sealed class EmailSenderOptionsTests
{
    private const string ValidEndpoint = "https://acs-example.europe.communication.azure.com/";

    private static EmailSenderOptions Acs() => new()
    {
        Provider = "Acs",
        AcsEndpoint = ValidEndpoint,
        SenderAddress = "DoNotReply@0a0a0a0a.azurecomm.net",
        SenderDisplayName = "AIAnimalFind",
        WebBaseUrl = "https://aianimalfind.example",
    };

    private static EmailSenderOptions Pickup() => new()
    {
        Provider = "Pickup",
        SenderAddress = "DoNotReply@aianimalfind.example",
        WebBaseUrl = "https://localhost:7200",
    };

    private static ValidateOptionsResultView Validate(EmailSenderOptions options, string environment = "Production")
    {
        var host = new Mock<IHostEnvironment>();
        host.SetupGet(h => h.EnvironmentName).Returns(environment);
        var result = new EmailSenderOptionsValidator(host.Object).Validate(null, options);
        return new ValidateOptionsResultView(result.Succeeded, result.Failures?.ToArray() ?? []);
    }

    private sealed record ValidateOptionsResultView(bool Succeeded, string[] Failures);

    [Fact]
    public void ValidAcsConfiguration_PassesInProduction()
    {
        Validate(Acs()).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void ValidPickupConfiguration_PassesInDevelopment()
    {
        Validate(Pickup(), "Development").Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Pickup_OutsideDevelopment_IsRefused_NamingOnlyTheKey()
    {
        var result = Validate(Pickup(), "Production");

        result.Failures.ShouldContain($"{EmailSenderOptions.ProviderKey} must be Acs outside Development.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void MissingProvider_Fails_NamingTheKey(string? provider)
    {
        var options = Acs();
        options.Provider = provider;

        Validate(options).Failures.ShouldContain($"{EmailSenderOptions.ProviderKey} is required (Acs or Pickup).");
    }

    [Fact]
    public void UnknownProvider_Fails_WithoutEchoingTheValue()
    {
        var options = Acs();
        options.Provider = "Smtp-secret-host";

        var result = Validate(options);

        result.Failures.ShouldContain($"{EmailSenderOptions.ProviderKey} must be Acs or Pickup.");
        result.Failures.ShouldAllBe(text => !text.Contains("Smtp-secret-host"));
    }

    [Theory]
    [InlineData("acs")]
    [InlineData("ACS")]
    [InlineData(" Acs ")]
    public void ProviderName_IsCaseInsensitive(string provider)
    {
        var options = Acs();
        options.Provider = provider;

        Validate(options).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Acs_WithoutEndpoint_FailsNamingOnlyTheEndpointKey()
    {
        var options = Acs();
        options.AcsEndpoint = null;

        Validate(options).Failures.ShouldBe([$"{EmailSenderOptions.AcsEndpointKey} is required."]);
    }

    [Theory]
    [InlineData("http://acs-example.europe.communication.azure.com/")]
    [InlineData("https://acs-example.europe.communication.azure.com/path")]
    [InlineData("https://acs-example.europe.communication.azure.com/?key=abc")]
    [InlineData("https://acs-example.europe.communication.azure.com/#frag")]
    [InlineData("https://user:pw@acs-example.europe.communication.azure.com/")]
    [InlineData("https://acs-example.europe.communication.azure.com:8443/")]
    [InlineData("https://evil.example.org/")]
    [InlineData("https://communication.azure.com/")]
    [InlineData("https://acs.communication.azure.com.evil.example/")]
    [InlineData("https://evilcommunication.azure.com/")]
    [InlineData("endpoint=https://acs.communication.azure.com/;accesskey=abc")]
    [InlineData("not a url")]
    public void Acs_BadEndpoint_Fails_AndTheMessageNeverContainsTheValue(string endpoint)
    {
        var options = Acs();
        options.AcsEndpoint = endpoint;

        var result = Validate(options);

        result.Succeeded.ShouldBeFalse();
        result.Failures.ShouldHaveSingleItem().ShouldStartWith(EmailSenderOptions.AcsEndpointKey);
        result.Failures.ShouldAllBe(text => !text.Contains("evil") && !text.Contains("accesskey") && !text.Contains("pw@") && !text.Contains("abc"));
    }

    [Fact]
    public void Pickup_DoesNotNeedAnAcsEndpoint()
    {
        var options = Pickup();
        options.AcsEndpoint = null;

        Validate(options, "Development").Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-address")]
    [InlineData("Name <a@example.org>")]
    [InlineData("a@example.org\r\nBcc: b@example.org")]
    public void BadSenderAddress_Fails_NamingTheKey(string? address)
    {
        var options = Acs();
        options.SenderAddress = address;

        var result = Validate(options);

        result.Failures.ShouldHaveSingleItem().ShouldStartWith(EmailSenderOptions.SenderAddressKey);
        result.Failures.ShouldAllBe(text => !text.Contains("Bcc"));
    }

    [Theory]
    [InlineData("Bad\r\nName")]
    [InlineData("Quote\"Name")]
    [InlineData("<Name>")]
    public void BadDisplayName_Fails(string displayName)
    {
        var options = Acs();
        options.SenderDisplayName = displayName;

        Validate(options).Failures.ShouldHaveSingleItem().ShouldStartWith(EmailSenderOptions.SenderDisplayNameKey);
    }

    [Fact]
    public void DisplayName_IsOptional_AndCapped()
    {
        var options = Acs();
        options.SenderDisplayName = null;
        Validate(options).Succeeded.ShouldBeTrue();

        options.SenderDisplayName = new string('n', EmailSenderOptions.MaxDisplayNameLength + 1);
        Validate(options).Failures.ShouldHaveSingleItem().ShouldStartWith(EmailSenderOptions.SenderDisplayNameKey);
    }

    [Theory]
    [InlineData("relative/folder")]
    [InlineData("")]
    public void Pickup_RelativeDirectory_Fails(string directory)
    {
        var options = Pickup();
        options.PickupDirectory = directory;

        Validate(options, "Development").Failures.ShouldHaveSingleItem().ShouldStartWith(EmailSenderOptions.PickupDirectoryKey);
    }

    [Fact]
    public void Pickup_AbsoluteDirectory_Passes()
    {
        var options = Pickup();
        options.PickupDirectory = Path.Combine(Path.GetTempPath(), "mail");

        Validate(options, "Development").Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ftp://aianimalfind.example")]
    [InlineData("https://aianimalfind.example/app")]
    [InlineData("https://aianimalfind.example/?x=1")]
    [InlineData("https://user:pw@aianimalfind.example")]
    [InlineData("aianimalfind.example")]
    public void BadWebBaseUrl_Fails_NamingTheKey(string? url)
    {
        var options = Acs();
        options.WebBaseUrl = url;

        var result = Validate(options);

        result.Failures.ShouldHaveSingleItem().ShouldStartWith(EmailSenderOptions.WebBaseUrlKey);
        result.Failures.ShouldAllBe(text => !text.Contains("pw@"));
    }

    [Theory]
    [InlineData("http://localhost:5200", "Development", true)]
    [InlineData("http://127.0.0.1:5200", "Development", true)]
    [InlineData("http://localhost:5200", "Production", false)]
    [InlineData("http://aianimalfind.example", "Development", false)]
    [InlineData("https://localhost:7200", "Production", true)]
    public void WebBaseUrl_HttpOnlyForLocalhostInDevelopment(string url, string environment, bool valid)
    {
        var options = Acs();
        options.WebBaseUrl = url;

        Validate(options, environment).Succeeded.ShouldBe(valid);
    }

    [Fact]
    public void EveryProblem_IsReportedAtOnce()
    {
        var result = Validate(new EmailSenderOptions());

        result.Failures.Length.ShouldBe(3);
        result.Failures.ShouldContain(text => text.StartsWith(EmailSenderOptions.ProviderKey, StringComparison.Ordinal));
        result.Failures.ShouldContain(text => text.StartsWith(EmailSenderOptions.SenderAddressKey, StringComparison.Ordinal));
        result.Failures.ShouldContain(text => text.StartsWith(EmailSenderOptions.WebBaseUrlKey, StringComparison.Ordinal));
    }
}
