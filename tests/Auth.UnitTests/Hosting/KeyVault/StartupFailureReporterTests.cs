using Auth.Api.Hosting.KeyVault;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.Hosting.KeyVault;

public sealed class StartupFailureReporterTests
{
    private static OptionsValidationException Validation(params string[] failures) =>
        new("name", typeof(object), failures);

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S3")]
    public void TryDescribe_KeyVaultStartupException_GivesItsMessage()
    {
        StartupFailureReporter.TryDescribe(new KeyVaultStartupException("vault problem 'KeyVault:Uri'"), out var message).ShouldBeTrue();

        message.ShouldBe("vault problem 'KeyVault:Uri'");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S4")]
    public void TryDescribe_OptionsValidationException_GivesTheFailuresJoined()
    {
        StartupFailureReporter.TryDescribe(Validation("first failure", "second failure"), out var message).ShouldBeTrue();

        message.ShouldBe("first failure; second failure");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S4")]
    public void TryDescribe_AggregateOfOnlyValidationFailures_GivesAllMessages()
    {
        var aggregate = new AggregateException(Validation("first failure"), Validation("second failure"));

        StartupFailureReporter.TryDescribe(aggregate, out var message).ShouldBeTrue();

        message.ShouldBe("first failure; second failure");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S4")]
    public void TryDescribe_NestedAggregateOfOnlyValidationFailures_IsFlattened()
    {
        var aggregate = new AggregateException(new AggregateException(Validation("first failure")), Validation("second failure"));

        StartupFailureReporter.TryDescribe(aggregate, out var message).ShouldBeTrue();

        message.ShouldContain("first failure");
        message.ShouldContain("second failure");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S5")]
    public void TryDescribe_AggregateWithAnotherExceptionInIt_IsNotHandled()
    {
        var aggregate = new AggregateException(Validation("first failure"), new InvalidOperationException("a bug"));

        StartupFailureReporter.TryDescribe(aggregate, out var message).ShouldBeFalse();

        message.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S5")]
    public void TryDescribe_EmptyAggregate_IsNotHandled()
    {
        StartupFailureReporter.TryDescribe(new AggregateException(), out _).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S5")]
    public void TryDescribe_HostAbortedException_IsNotHandled_SoEfToolingKeepsWorking()
    {
        StartupFailureReporter.TryDescribe(new HostAbortedException(), out var message).ShouldBeFalse();

        message.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S5")]
    public void TryDescribe_AnyOtherException_IsNotHandled()
    {
        StartupFailureReporter.TryDescribe(new InvalidOperationException("a bug"), out _).ShouldBeFalse();
        StartupFailureReporter.TryDescribe(new KeyNotFoundException(), out _).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S3")]
    public void TryDescribe_ValidationWithoutFailures_StillGivesAFixedLine()
    {
        StartupFailureReporter.TryDescribe(Validation(), out var message).ShouldBeTrue();

        message.ShouldBe("Configuration validation failed.");
    }
}
