using Main.Api.Hosting;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Hosting;

public sealed class StartupFailureReporterTests
{
    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void TryDescribe_StartupConfigurationException_IsAnOneLineMessage()
    {
        StartupFailureReporter.TryDescribe(new StartupConfigurationException("ConnectionStrings:MainDb is required."), out var message).ShouldBeTrue();

        message.ShouldBe("ConnectionStrings:MainDb is required.");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public void TryDescribe_OptionsValidationException_JoinsTheFailures()
    {
        var exception = new OptionsValidationException("x", typeof(object), ["A is required.", "B is invalid."]);

        StartupFailureReporter.TryDescribe(exception, out var message).ShouldBeTrue();

        message.ShouldBe("A is required.; B is invalid.");
    }

    [Fact]
    public void TryDescribe_OptionsValidationExceptionWithoutFailures_GetsAGenericLine()
    {
        StartupFailureReporter.TryDescribe(new OptionsValidationException("x", typeof(object), []), out var message).ShouldBeTrue();

        message.ShouldBe("Configuration validation failed.");
    }

    [Fact]
    public void TryDescribe_AggregateOfOnlyOptionsFailures_IsDescribed()
    {
        var aggregate = new AggregateException(
            new OptionsValidationException("a", typeof(object), ["A bad."]),
            new OptionsValidationException("b", typeof(object), ["B bad."]));

        StartupFailureReporter.TryDescribe(aggregate, out var message).ShouldBeTrue();

        message.ShouldBe("A bad.; B bad.");
    }

    [Fact]
    public void TryDescribe_AggregateWithAnythingElse_PropagatesAsABug()
    {
        var aggregate = new AggregateException(new OptionsValidationException("a", typeof(object), ["A bad."]), new InvalidOperationException("bug"));

        StartupFailureReporter.TryDescribe(aggregate, out var message).ShouldBeFalse();
        message.ShouldBeNull();
    }

    [Fact]
    public void TryDescribe_AnyOtherException_IsNotAConfigurationProblem()
    {
        StartupFailureReporter.TryDescribe(new InvalidOperationException("bug"), out _).ShouldBeFalse();
        StartupFailureReporter.TryDescribe(new HostAbortedStandIn(), out _).ShouldBeFalse();
        Should.Throw<ArgumentNullException>(() => StartupFailureReporter.TryDescribe(null!, out _));
    }

    [Fact]
    public void StartupConfigurationException_Constructors_KeepTheMessage()
    {
        new StartupConfigurationException().Message.ShouldBe("The configuration is invalid.");
        new StartupConfigurationException("m", new InvalidOperationException()).InnerException.ShouldNotBeNull();
    }

    private sealed class HostAbortedStandIn : Exception;
}
