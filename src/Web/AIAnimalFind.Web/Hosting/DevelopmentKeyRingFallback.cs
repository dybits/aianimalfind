using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;

namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// Development only (FEAT-018, US-7 "Storage unreachable"): when Azure addresses are configured on a developer machine but the store cannot be used,
/// the ring continues in memory instead of stopping the start. Hosted never uses this: there a store failure ends the start.
/// </summary>
internal sealed class FallbackXmlRepository(IXmlRepository primary, ILogger logger) : IXmlRepository
{
    private readonly List<XElement> _memory = [];
    private readonly Lock _gate = new();
    private volatile bool _failedOver;

    /// <summary>True once the store failed and the ring lives in memory.</summary>
    public bool FailedOver => _failedOver;

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        if (!_failedOver)
        {
            try
            {
                return primary.GetAllElements();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                FailOver();
            }
        }

        lock (_gate)
        {
            return [.. _memory];
        }
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        if (!_failedOver)
        {
            try
            {
                primary.StoreElement(element, friendlyName);
                return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                FailOver();
            }
        }

        lock (_gate)
        {
            _memory.Add(element);
        }
    }

    internal void FailOver()
    {
        if (!_failedOver)
        {
            _failedOver = true;
            DataProtectionLog.FellBackInDevelopment(logger, KeyRingFailure.StorageUnreachable);
        }
    }
}

/// <summary>Wraps with the Key Vault key while the store works; after a failover (or when the vault cannot wrap) keys stay in memory without wrapping.</summary>
internal sealed class FallbackXmlEncryptor(IXmlEncryptor primary, FallbackXmlRepository repository) : IXmlEncryptor
{
    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        if (!repository.FailedOver)
        {
            try
            {
                return primary.Encrypt(plaintextElement);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The vault key cannot be used: move the whole ring to memory FIRST, so the unwrapped key is never written to the real store.
                repository.FailOver();
            }
        }

        return new NullXmlEncryptor().Encrypt(plaintextElement);
    }
}
