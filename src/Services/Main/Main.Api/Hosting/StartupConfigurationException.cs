namespace Main.Api.Hosting;

/// <summary>
/// A configuration mistake detected before the host runs. The message names only the configuration key and the kind of mistake,
/// never a value; <c>StartupFailureReporter</c> prints it as one line and the process exits with code 1.
/// </summary>
internal sealed class StartupConfigurationException : Exception
{
    public StartupConfigurationException()
        : base("The configuration is invalid.")
    {
    }

    public StartupConfigurationException(string message)
        : base(message)
    {
    }

    public StartupConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
