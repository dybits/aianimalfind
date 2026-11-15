namespace AiAnalysis.Infrastructure.KeyVault;

/// <summary>
/// A Key Vault configuration problem that stops the start-up. The message names configuration keys, the vault host and what
/// to do - never a secret value, a token or an SDK response. It deliberately has no inner exception: SDK exceptions carry
/// response bodies that must not reach a terminal or a log.
/// </summary>
public sealed class KeyVaultStartupException : Exception
{
    /// <summary>Creates the exception with a value-free message.</summary>
    /// <param name="message">What is wrong and how to fix it.</param>
    public KeyVaultStartupException(string message)
        : base(message)
    {
    }
}
