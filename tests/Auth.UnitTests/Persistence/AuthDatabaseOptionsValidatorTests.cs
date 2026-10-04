using Auth.Infrastructure.Persistence;

namespace Auth.UnitTests.Persistence;

public sealed class AuthDatabaseOptionsValidatorTests
{
    private readonly AuthDatabaseOptionsValidator _validator = new();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("AC", "US-2/S5")]
    public void Validate_ConnectionStringMissing_FailsAndNamesTheKey(string? connectionString)
    {
        var result = _validator.Validate(null, new AuthDatabaseOptions { ConnectionString = connectionString });

        result.Failed.ShouldBeTrue();
        var message = result.FailureMessage.ShouldNotBeNull();
        message.ShouldContain("'ConnectionStrings:AuthDb'");
        message.ShouldContain("dotnet user-secrets set");
    }

    [Fact]
    [Trait("AC", "US-2/S5")]
    public void Validate_ConnectionStringPresent_Succeeds()
    {
        var result = _validator.Validate(null, new AuthDatabaseOptions { ConnectionString = "Server=tcp:db.example,1433;Database=auth" });

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Validate_ConnectionStringMissing_FailureMessageContainsNoValue()
    {
        var result = _validator.Validate(null, new AuthDatabaseOptions { ConnectionString = " " });

        var message = result.FailureMessage.ShouldNotBeNull();
        message.ShouldNotContain("Server=");
        message.ShouldNotContain("Password=");
    }
}
