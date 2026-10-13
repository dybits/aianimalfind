using AIAnimalFind.Web.Hosting;

namespace AIAnimalFind.Web.UnitTests.Configuration;

public sealed class GoogleOptionsValidatorTests
{
    private const string ValidClientId = "729125883378-vd577nc3pg89euvahc5hglee0gk50bpp.apps.googleusercontent.com";

    private readonly GoogleOptionsValidator _validator = new();

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S9")]
    public void Validate_Defaults_AreDisabledAndValid()
    {
        var options = new GoogleOptions();

        options.Enabled.ShouldBeFalse();
        _validator.Validate(null, options).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S9")]
    [InlineData(null)]
    [InlineData("not-a-client-id")]
    public void Validate_Disabled_DoesNotCheckTheClientId(string? clientId)
    {
        _validator.Validate(null, new GoogleOptions { Enabled = false, ClientId = clientId }).Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void Validate_EnabledWithAValidClientId_Succeeds()
    {
        _validator.Validate(null, new GoogleOptions { Enabled = true, ClientId = ValidClientId }).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S8")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EnabledWithoutClientId_FailsNamingOnlyTheKeys(string? clientId)
    {
        var result = _validator.Validate(null, new GoogleOptions { Enabled = true, ClientId = clientId });

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldHaveSingleItem().ShouldBe("Authentication:Google:ClientId is required when Authentication:Google:Enabled is true.");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S8")]
    [InlineData("729125883378.apps.googleusercontent.com")]
    [InlineData("abc-def.apps.googleusercontent.com")]
    [InlineData("729125883378-VD577.apps.googleusercontent.com")]
    [InlineData("729125883378-vd577.apps.googleusercontent.com.evil.example")]
    [InlineData("https://729125883378-vd577.apps.googleusercontent.com")]
    [InlineData("729125883378-vd577.apps.googleusercontent.com\n")]
    public void Validate_EnabledWithAMalformedClientId_FailsWithoutEchoingTheValue(string clientId)
    {
        var result = _validator.Validate(null, new GoogleOptions { Enabled = true, ClientId = clientId });

        result.Failed.ShouldBeTrue();
        var message = result.Failures.ShouldHaveSingleItem();
        message.ShouldStartWith("Authentication:Google:ClientId must be");
        message.ShouldNotContain("evil.example");
        message.ShouldNotContain(clientId.Trim());
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void Validate_EnabledWithAnOverlongClientId_Fails()
    {
        var clientId = "729125883378-" + new string('a', 250) + ".apps.googleusercontent.com";

        var result = _validator.Validate(null, new GoogleOptions { Enabled = true, ClientId = clientId });

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldHaveSingleItem().ShouldContain("Authentication:Google:ClientId");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void Validate_NullOptions_Throws()
    {
        Should.Throw<ArgumentNullException>(() => _validator.Validate(null, null!));
    }
}
