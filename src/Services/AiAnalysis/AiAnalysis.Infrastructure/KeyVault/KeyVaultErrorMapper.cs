using System.Net.Sockets;
using System.Text.RegularExpressions;
using Azure;
using Azure.Identity;

namespace AiAnalysis.Infrastructure.KeyVault;

/// <summary>
/// Turns the exception of a failed vault load into a <see cref="KeyVaultStartupException"/>. A message uses only the HTTP
/// status, a sanitised error code and the vault host - never the SDK message, a response body or a header, because those
/// can carry object ids, tenant ids or token fragments.
/// </summary>
internal static partial class KeyVaultErrorMapper
{
    private const int MaxDepth = 8;

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,64}$")]
    private static partial Regex SafeErrorCode();

    /// <summary>Returns the mapped exception, or <see langword="null"/> when the failure is not a known configuration problem.</summary>
    /// <param name="exception">The exception thrown while loading the vault.</param>
    /// <param name="vaultHost">The host name of the vault.</param>
    public static KeyVaultStartupException? Map(Exception exception, string vaultHost)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var visited = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        return Find(exception, vaultHost, 0, visited);
    }

    private static KeyVaultStartupException? Find(Exception exception, string host, int depth, HashSet<Exception> visited)
    {
        if (depth > MaxDepth || !visited.Add(exception))
        {
            return null;
        }

        var mapped = MapKnown(exception, host);
        if (mapped is not null)
        {
            return mapped;
        }

        if (exception is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions)
            {
                var fromInner = Find(inner, host, depth + 1, visited);
                if (fromInner is not null)
                {
                    return fromInner;
                }
            }
        }

        return exception.InnerException is null ? null : Find(exception.InnerException, host, depth + 1, visited);
    }

    private static KeyVaultStartupException? MapKnown(Exception exception, string host) => exception switch
    {
        // CredentialUnavailableException derives from AuthenticationFailedException.
        AuthenticationFailedException => new KeyVaultStartupException(
            $"Could not get an Azure token for Key Vault {host} (configuration '{KeyVaultUriValidator.ConfigurationKey}'). " +
            "Development: run 'az login --tenant <tenant-id>'. Azure: assign a managed identity with 'Key Vault Secrets User'."),

        RequestFailedException { Status: 401 or 403 } failed => new KeyVaultStartupException(
            $"Access to Key Vault {host} was denied (HTTP {failed.Status}, {SafeCode(failed.ErrorCode)}). " +
            $"The signed-in identity needs 'Key Vault Secrets User' (or Officer) on the vault. Configuration '{KeyVaultUriValidator.ConfigurationKey}'."),

        RequestFailedException { Status: 0 } => Unreachable(host),

        RequestFailedException failed => new KeyVaultStartupException(
            $"Key Vault {host} returned HTTP {failed.Status} ({SafeCode(failed.ErrorCode)}) at start-up. Configuration '{KeyVaultUriValidator.ConfigurationKey}'."),

        HttpRequestException or SocketException or TaskCanceledException or TimeoutException => Unreachable(host),

        _ => null,
    };

    private static KeyVaultStartupException Unreachable(string host) => new(
        $"Key Vault {host} is unreachable (network, DNS or wrong name). Check configuration '{KeyVaultUriValidator.ConfigurationKey}' and your connection.");

    private static string SafeCode(string? errorCode) =>
        errorCode is not null && SafeErrorCode().IsMatch(errorCode) ? errorCode : "no error code";
}
