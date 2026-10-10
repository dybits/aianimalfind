using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Options;

namespace Auth.Api.Hosting.KeyVault;

/// <summary>
/// Decides which start-up failures are configuration problems that end the process with one value-free line and exit code 1.
/// Everything else (a bug, or the <c>HostAbortedException</c> that EF tooling uses to stop the host) propagates unchanged.
/// </summary>
internal static class StartupFailureReporter
{
    /// <summary>
    /// Recognises <see cref="KeyVaultStartupException"/>, <see cref="StartupConfigurationException"/>, <see cref="OptionsValidationException"/> and an
    /// <see cref="AggregateException"/> that contains only options validation failures. No stack trace and no inner message
    /// is included.
    /// </summary>
    /// <param name="exception">The exception that stopped the start-up.</param>
    /// <param name="message">The one-line, value-free description.</param>
    public static bool TryDescribe(Exception exception, [NotNullWhen(true)] out string? message)
    {
        ArgumentNullException.ThrowIfNull(exception);

        switch (exception)
        {
            case KeyVaultStartupException keyVault:
                message = keyVault.Message;
                return true;

            case StartupConfigurationException configuration:
                message = configuration.Message;
                return true;

            case OptionsValidationException validation:
                message = Describe(validation);
                return true;

            case AggregateException aggregate:
                var inner = aggregate.Flatten().InnerExceptions;
                if (inner.Count > 0 && inner.All(e => e is OptionsValidationException))
                {
                    message = string.Join("; ", inner.Cast<OptionsValidationException>().Select(Describe));
                    return true;
                }

                break;
        }

        message = null;
        return false;
    }

    private static string Describe(OptionsValidationException exception) =>
        exception.Failures.Any() ? string.Join("; ", exception.Failures) : "Configuration validation failed.";
}
