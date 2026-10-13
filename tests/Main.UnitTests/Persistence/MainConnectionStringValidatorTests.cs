using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Persistence;

/// <summary>Main holds no secret (ADR-0012 section 5): a connection string with a credential, or without Entra, fails the start, naming only the key.</summary>
public sealed class MainConnectionStringValidatorTests
{
    private static readonly MainConnectionStringValidator _validator = new();

    private static Microsoft.Extensions.Options.ValidateOptionsResult Validate(string? connectionString) =>
        _validator.Validate(null, new MainDatabaseOptions { ConnectionString = connectionString });

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData("Server=tcp:db.example,1433;Database=main;Authentication=Active Directory Default;Encrypt=True")]
    [InlineData("Server=tcp:db.example,1433;Database=main;Authentication=Active Directory Default;Encrypt=Strict;Connect Timeout=60")]
    [InlineData("Server=tcp:db.example,1433;Database=main;Authentication=Active Directory Managed Identity;Encrypt=True")]
    [InlineData("Server=tcp:db.example,1433;Database=main;Authentication=ActiveDirectoryDefault")]
    public void Validate_EntraConnectionStringsWithoutCredentials_AreAccepted(string connectionString)
    {
        Validate(connectionString).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_Missing_NamesTheKey(string? connectionString)
    {
        var result = Validate(connectionString);

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("ConnectionStrings:MainDb");
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData("Server=x;Database=main;User ID=a;Password=b")]
    [InlineData("Server=x;Database=main;User ID=a;Pwd=b;Authentication=Active Directory Default")]
    [InlineData("Server=x;Database=main;Password=secret-value;Authentication=Active Directory Default")]
    [InlineData("Server=x;Database=main;User Id=sa;Authentication=Active Directory Default")]
    [InlineData("Server=x;Database=main;Integrated Security=True")]
    [InlineData("Server=x;Database=main;Authentication=Active Directory Password;Encrypt=True")]
    [InlineData("Server=x;Database=main;Authentication=Active Directory Service Principal;Encrypt=True")]
    [InlineData("Server=x;Database=main;Authentication=Sql Password;Encrypt=True")]
    [InlineData("Server=x;Database=main;Encrypt=True")]
    [InlineData("Server=x;Database=main;Authentication=Active Directory Default;Encrypt=False")]
    [InlineData("this is not a connection string")]
    [InlineData("Server=x;Unknown Keyword=1")]
    public void Validate_CredentialsOtherAuthenticationOrNoEncryption_AreRejected(string connectionString)
    {
        var result = Validate(connectionString);

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("ConnectionStrings:MainDb");
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData("Server=x;Database=main;User ID=alice;Password=hunter2-super-secret")]
    [InlineData("Server=x;Database=main;Pwd=hunter2-super-secret;Authentication=Active Directory Default")]
    [InlineData("Server=x;Database=mainsecretname;Authentication=Active Directory Password;Encrypt=True")]
    [InlineData("Server=x;Unknown Keyword=hunter2-super-secret")]
    public void Validate_FailureMessage_NeverContainsAnyPartOfTheValue(string connectionString)
    {
        var message = Validate(connectionString).FailureMessage!;

        message.ShouldNotContain("hunter2");
        message.ShouldNotContain("alice");
        message.ShouldNotContain("secret");
        message.ShouldNotContain("Server=x");
        message.ShouldNotContain("Keyword");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void TestConfiguration_ConnectionString_IsAccepted()
    {
        Validate(TestConfiguration.ValidConnectionString).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void Validate_NullOptions_Throws()
    {
        Should.Throw<ArgumentNullException>(() => _validator.Validate(null, null!));
    }
}
