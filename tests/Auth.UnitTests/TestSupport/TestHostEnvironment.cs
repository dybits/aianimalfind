using Microsoft.Extensions.Hosting;
using Moq;

namespace Auth.UnitTests.TestSupport;

/// <summary>A host environment with a given name, for the registration code that depends on it.</summary>
internal static class TestHostEnvironment
{
    public static IHostEnvironment Named(string name) => Mock.Of<IHostEnvironment>(environment => environment.EnvironmentName == name);

    public static IHostEnvironment Development() => Named(Environments.Development);

    public static IHostEnvironment Production() => Named(Environments.Production);
}
