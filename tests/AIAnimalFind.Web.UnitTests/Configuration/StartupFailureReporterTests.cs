using AIAnimalFind.Web.Hosting;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.UnitTests.Configuration;

public sealed class StartupFailureReporterTests
{
    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void TryDescribe_ConfigurationException_ReturnsItsMessage()
    {
        StartupFailureReporter.TryDescribe(new StartupConfigurationException("AuthApi:BaseUrl is required."), out var message).ShouldBeTrue();

        message.ShouldBe("AuthApi:BaseUrl is required.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void TryDescribe_OptionsValidationException_JoinsTheFailures()
    {
        var exception = new OptionsValidationException("name", typeof(object), ["A failed.", "B failed."]);

        StartupFailureReporter.TryDescribe(exception, out var message).ShouldBeTrue();

        message.ShouldBe("A failed.; B failed.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void TryDescribe_OptionsValidationExceptionWithoutFailures_ReturnsGenericLine()
    {
        var exception = new OptionsValidationException("name", typeof(object), []);

        StartupFailureReporter.TryDescribe(exception, out var message).ShouldBeTrue();

        message.ShouldBe("Configuration validation failed.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void TryDescribe_AggregateOfOptionsFailures_JoinsAll()
    {
        var aggregate = new AggregateException(
            new OptionsValidationException("a", typeof(object), ["A failed."]),
            new OptionsValidationException("b", typeof(object), ["B failed."]));

        StartupFailureReporter.TryDescribe(aggregate, out var message).ShouldBeTrue();

        message.ShouldBe("A failed.; B failed.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void TryDescribe_AggregateWithOtherException_IsNotHandled()
    {
        var aggregate = new AggregateException(
            new OptionsValidationException("a", typeof(object), ["A failed."]),
            new InvalidOperationException("bug"));

        StartupFailureReporter.TryDescribe(aggregate, out var message).ShouldBeFalse();

        message.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void TryDescribe_EmptyAggregate_IsNotHandled()
    {
        StartupFailureReporter.TryDescribe(new AggregateException(), out _).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void TryDescribe_OtherException_IsNotHandled()
    {
        StartupFailureReporter.TryDescribe(new InvalidOperationException("bug"), out var message).ShouldBeFalse();

        message.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void TryDescribe_Null_Throws()
    {
        Should.Throw<ArgumentNullException>(() => StartupFailureReporter.TryDescribe(null!, out _));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S8")]
    public void ConfigurationException_DefaultConstructors_HaveMessages()
    {
        new StartupConfigurationException().Message.ShouldBe("The configuration is invalid.");
        new StartupConfigurationException("x", new InvalidOperationException()).InnerException.ShouldNotBeNull();
    }
}
