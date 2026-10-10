namespace Auth.Api.Hosting;

/// <summary>
/// A configuration mistake detected before the host is built (for example the bootstrap email in a JSON file). The message names
/// only the configuration key and the kind of source, never a value; <c>StartupFailureReporter</c> prints it as one line and the
/// process exits with code 1.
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
