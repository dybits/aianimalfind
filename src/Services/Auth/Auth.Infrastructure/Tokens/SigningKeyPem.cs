using System.Security.Cryptography;

namespace Auth.Infrastructure.Tokens;

/// <summary>Imports RSA keys from PEM text. Failure descriptions never contain key material.</summary>
internal static class SigningKeyPem
{
    /// <summary>The smallest accepted RSA key size in bits.</summary>
    public const int MinimumKeySizeInBits = 2048;

    /// <summary>
    /// Imports an RSA private key. Returns <see langword="null"/> and a problem text (without key material) when the
    /// PEM is not a private RSA key of at least <see cref="MinimumKeySizeInBits"/> bits.
    /// </summary>
    public static RSA? TryImportPrivateKey(string pem, out string? problem)
    {
        var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(pem);
            _ = rsa.ExportParameters(includePrivateParameters: true);
        }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException)
        {
            rsa.Dispose();
            problem = "must be an RSA private key in PKCS#8 PEM format";
            return null;
        }

        if (rsa.KeySize < MinimumKeySizeInBits)
        {
            rsa.Dispose();
            problem = $"must be an RSA key of at least {MinimumKeySizeInBits} bits";
            return null;
        }

        problem = null;
        return rsa;
    }

    /// <summary>
    /// Imports an RSA public key from a PEM. Only <c>PUBLIC KEY</c> and <c>RSA PUBLIC KEY</c> blocks are accepted: a
    /// private key pasted into configuration that is meant to be non-secret is rejected, not silently reduced to its
    /// public part. Returns <see langword="null"/> when the PEM is not such a key of at least
    /// <see cref="MinimumKeySizeInBits"/> bits.
    /// </summary>
    public static RSA? TryImportPublicKey(string pem)
    {
        if (!ContainsOnlyPublicKeyBlocks(pem))
        {
            return null;
        }

        using var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(pem);
            var publicOnly = RSA.Create();
            publicOnly.ImportParameters(rsa.ExportParameters(includePrivateParameters: false));
            if (publicOnly.KeySize < MinimumKeySizeInBits)
            {
                publicOnly.Dispose();
                return null;
            }

            return publicOnly;
        }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException)
        {
            return null;
        }
    }

    private static bool ContainsOnlyPublicKeyBlocks(string pem)
    {
        var remaining = pem.AsSpan();
        var found = false;
        while (PemEncoding.TryFind(remaining, out var fields))
        {
            var label = remaining[fields.Label];
            if (!label.SequenceEqual("PUBLIC KEY") && !label.SequenceEqual("RSA PUBLIC KEY"))
            {
                return false;
            }

            found = true;
            remaining = remaining[fields.Location.End..];
        }

        return found;
    }
}
