using Auth.Infrastructure.Persistence;

namespace Auth.UnitTests.Persistence;

public sealed class AuthDatabaseOptionsValidatorTests
{
    private readonly AuthDatabaseOptionsValidator _validator = new();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("AC", "US-2/S4")]
    [Trait("AC", "FEAT-002/US-3/S1")]
    [Trait("AC", "FEAT-002/US-1/S4")]
    public void Validate_ConnectionStringMissing_FailsAndNamesTheKey(string? connectionString)
    {
        var result = _validator.Validate(null, new AuthDatabaseOptions { ConnectionString = connectionString });

        result.Failed.ShouldBeTrue();
        var message = result.FailureMessage.ShouldNotBeNull();
        message.ShouldContain("'ConnectionStrings:AuthDb'");
        message.ShouldContain("'ConnectionStrings--AuthDb'");
        message.ShouldContain("Azure Key Vault");
        message.ShouldNotContain("user-secrets");
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Validate_ConnectionStringPresent_Succeeds()
    {
        var result = _validator.Validate(null, new AuthDatabaseOptions { ConnectionString = "Server=tcp:db.example,1433;Database=auth" });

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-2/S4")]
    public void Validate_ConnectionStringMissing_FailureMessageContainsNoKeyValuePairs()
    {
        var result = _validator.Validate(null, new AuthDatabaseOptions { ConnectionString = " " });

        // A connection string is a list of key=value pairs; the message must name the configuration key only.
        result.FailureMessage.ShouldNotBeNull().ShouldNotContain("=");
    }
}
