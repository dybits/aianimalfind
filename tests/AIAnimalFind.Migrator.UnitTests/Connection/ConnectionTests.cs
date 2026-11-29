using AIAnimalFind.Migrator.Connection;
using AIAnimalFind.Migrator.Model;

namespace AIAnimalFind.Migrator.UnitTests.Connection;

public sealed class ConnectionStringFactoryTests
{
    [Fact]
    [Trait("AC", "FEAT-024/US-3/S4")]
    public void Create_ValidInput_BuildsTheCredentialFreeString()
    {
        var text = ConnectionStringFactory.Create("dev", "sdc2", "main");

        text.ShouldBe("Server=tcp:sql-aianimalfind-dev-sdc2.database.windows.net,1433;Database=main;Encrypt=True;Connect Timeout=60");
    }

    [Theory]
    [InlineData("SDC2")]
    [InlineData("sd")]
    [InlineData("sdc123")]
    [InlineData("sdc-2")]
    [InlineData("sdc2;Password=x")]
    [InlineData("")]
    [Trait("AC", "FEAT-024/US-3/S4")]
    public void Create_BadSuffix_IsRejected(string suffix)
    {
        Should.Throw<MigratorFailure>(() => ConnectionStringFactory.Create("dev", suffix, "main"));
    }

    [Theory]
    [InlineData("billing")]
    [InlineData("main;Database=master")]
    [InlineData("")]
    [Trait("AC", "FEAT-024/US-3/S4")]
    public void Create_BadDatabase_IsRejected(string database)
    {
        Should.Throw<MigratorFailure>(() => ConnectionStringFactory.Create("dev", "sdc2", database));
    }

    [Theory]
    [InlineData("Server=x;Database=main;Password=secret")]
    [InlineData("Server=x;Database=main;Pwd=secret")]
    [InlineData("Server=x;Database=main;User ID=sa")]
    [InlineData("Server=x;Database=main;UID=sa")]
    [InlineData("Server=x;Database=main;Authentication=Active Directory Default")]
    [InlineData("Server=x;Database=main;Integrated Security=True")]
    [InlineData("Server=x;Database=main;Trusted_Connection=True")]
    [InlineData("Server=x;Database=main;AccessToken=abc")]
    [Trait("AC", "FEAT-024/US-3/S4")]
    public void Validate_CredentialKeyword_IsRejected(string connectionString)
    {
        var failure = Should.Throw<MigratorFailure>(() => ConnectionStringFactory.Validate(connectionString));

        failure.Message.ShouldNotContain("secret");
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-3/S4")]
    public void Validate_PlainServerAndDatabase_IsAccepted()
    {
        Should.NotThrow(() => ConnectionStringFactory.Validate("Server=tcp:x,1433;Database=ai;Encrypt=True;Connect Timeout=60"));
    }
}

public sealed class SqlErrorMapTests
{
    [Theory]
    [InlineData(18456)]
    [InlineData(229)]
    [InlineData(262)]
    [InlineData(297)]
    [InlineData(300)]
    [InlineData(916)]
    [Trait("AC", "FEAT-024/US-2/S3")]
    public void Classify_PermissionNumbers_AreNeverRetried(int number)
    {
        SqlErrorMap.Classify(number).ShouldBe(SqlErrorKind.PermissionDenied);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S3")]
    public void Classify_40615_IsAFirewallRefusal()
    {
        SqlErrorMap.Classify(40615).ShouldBe(SqlErrorKind.Firewall);
    }

    [Theory]
    [InlineData(40613)]
    [InlineData(40197)]
    [InlineData(40501)]
    [InlineData(49918)]
    [InlineData(49919)]
    [InlineData(49920)]
    [InlineData(4060)]
    [InlineData(10928)]
    [InlineData(10929)]
    [InlineData(-2)]
    [Trait("AC", "FEAT-024/US-1/S4")]
    public void Classify_ResumeNumbersAndTimeout_AreWaking(int number)
    {
        SqlErrorMap.Classify(number).ShouldBe(SqlErrorKind.Waking);
    }

    [Theory]
    [InlineData(2714)]
    [InlineData(547)]
    [InlineData(0)]
    [Trait("AC", "FEAT-024/US-2/S1")]
    public void Classify_AnythingElse_IsOther(int number)
    {
        SqlErrorMap.Classify(number).ShouldBe(SqlErrorKind.Other);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-1/S4")]
    public void Classify_TimeoutException_IsWaking_AndOrdinaryExceptionIsOther()
    {
        SqlErrorMap.Classify(new TimeoutException()).ShouldBe(SqlErrorKind.Waking);
        SqlErrorMap.Classify(new InvalidOperationException()).ShouldBe(SqlErrorKind.Other);
        SqlErrorMap.Classify(new InvalidOperationException("outer", new TimeoutException())).ShouldBe(SqlErrorKind.Waking);
    }

    [Fact]
    [Trait("AC", "FEAT-024/US-2/S3")]
    public void PermissionMessage_NamesTheDatabase()
    {
        SqlErrorMap.PermissionMessage("ai").ShouldBe("permission denied for ai");
    }
}
