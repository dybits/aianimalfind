using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;

namespace AIAnimalFind.Web.Hosting;

/// <summary>Why the key ring cannot be used. A fixed code, never a value or an exception text.</summary>
internal enum KeyRingFailure
{
    /// <summary>The key store (Blob Storage) cannot be read or written, or the wrapping key is not reachable.</summary>
    StorageUnreachable,

    /// <summary>Keys are stored but none of them can be unwrapped: a new ring would silently sign every user out.</summary>
    KeysNotUnwrappable,

    /// <summary>Protecting and unprotecting a probe payload did not give the payload back.</summary>
    RoundTripFailed,
}

/// <summary>The key ring is not usable. Carries only <see cref="Reason"/>.</summary>
internal sealed class KeyRingUnusableException : Exception
{
    public KeyRingUnusableException()
        : this(KeyRingFailure.StorageUnreachable)
    {
    }

    public KeyRingUnusableException(string message)
        : base(message)
    {
    }

    public KeyRingUnusableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public KeyRingUnusableException(KeyRingFailure reason)
        : base($"The Data Protection key ring cannot be used: {reason}.")
    {
        Reason = reason;
    }

    /// <summary>The fixed failure code.</summary>
    public KeyRingFailure Reason { get; }
}

/// <summary>The start-up check of the key ring (FEAT-018, US-7), behind an interface so the start-up decision is unit tested with a mock.</summary>
internal interface IKeyRingCheck
{
    /// <summary>Completes when the ring is usable; throws <see cref="KeyRingUnusableException"/> when it is not.</summary>
    Task CheckAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Reads the stored keys first, then protects and unprotects a probe payload. Reading first matters: when the stored keys cannot be unwrapped the
/// framework does not fail, it creates a NEW key (verified by an experiment in FEAT-018 T8), which would silently sign every user out. So the
/// check calls <c>CreateEncryptor</c> on every stored, not revoked key (that is where the unwrap happens) and refuses when keys exist and none works.
/// </summary>
internal sealed class KeyRingCheck(IKeyManager keyManager, IDataProtectionProvider provider, ILogger<KeyRingCheck> logger) : IKeyRingCheck
{
    internal const string ProbePurpose = "AIAnimalFind.Web.KeyRingCheck";

    public Task CheckAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyCollection<IKey> keys;
        try
        {
            keys = keyManager.GetAllKeys();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new KeyRingUnusableException(KeyRingFailure.StorageUnreachable);
        }

        var candidates = keys.Where(key => !key.IsRevoked).ToList();
        var usable = candidates.Count(CanUnwrap);
        if (candidates.Count > 0 && usable == 0)
        {
            throw new KeyRingUnusableException(KeyRingFailure.KeysNotUnwrappable);
        }

        try
        {
            var protector = provider.CreateProtector(ProbePurpose);
            const string Probe = "key-ring-probe";
            if (protector.Unprotect(protector.Protect(Probe)) != Probe)
            {
                throw new KeyRingUnusableException(KeyRingFailure.RoundTripFailed);
            }
        }
        catch (KeyRingUnusableException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Creating the first key writes to the store and wraps with the vault key: a failure there is a storage or permission problem.
            throw new KeyRingUnusableException(KeyRingFailure.StorageUnreachable);
        }

        DataProtectionLog.Checked(logger, candidates.Count, usable);
        return Task.CompletedTask;
    }

    private static bool CanUnwrap(IKey key)
    {
        try
        {
            return key.CreateEncryptor() is not null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
    }
}
