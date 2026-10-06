using System.Security.Cryptography;

namespace Auth.Infrastructure.Tokens;

/// <summary>Imports RSA keys from PEM text. Failure descriptions never contain key material.</summary>
internal static class SigningKeyPem
{
    /// <summary>The smallest accepted RSA key size in bits.</summary>
    public const int MinimumKeySizeInBits = 2048;

    /// <summary>
    /// Imports an RSA private key. Accepted is exactly one PEM block labelled <c>PRIVATE KEY</c> (unencrypted PKCS#8) that
    /// holds an RSA key of at least <see cref="MinimumKeySizeInBits"/> bits. PKCS#1 (<c>RSA PRIVATE KEY</c>), encrypted
    /// keys, public keys, several blocks and non-RSA keys are rejected: the Key Vault secret has one documented format
    /// (FEAT-002). Bytes after the PKCS#8 structure inside the block are rejected; text outside the block (before the
    /// <c>BEGIN</c> line or after the <c>END</c> line) is ignored. Returns <see langword="null"/> and a problem text
    /// (without key material) otherwise.
    /// </summary>
    public static RSA? TryImportPrivateKey(string pem, out string? problem)
    {
        const string notPkcs8 = "must be an RSA private key in PKCS#8 PEM format";

        var der = TryReadSinglePkcs8Block(pem);
        if (der is null)
        {
            problem = notPkcs8;
            return null;
        }

        var rsa = RSA.Create();
        try
        {
            // The key is private by construction after a successful PKCS#8 import; exporting its parameters would only
            // copy the secret numbers into managed arrays that nobody zeroes. Trailing bytes are not accepted.
            rsa.ImportPkcs8PrivateKey(der, out var bytesRead);
            if (bytesRead != der.Length)
            {
                rsa.Dispose();
                problem = notPkcs8;
                return null;
            }
        }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException)
        {
            rsa.Dispose();
            problem = notPkcs8;
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(der);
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

    private static byte[]? TryReadSinglePkcs8Block(string pem)
    {
        var text = pem.AsSpan();
        if (!PemEncoding.TryFind(text, out var fields) || !text[fields.Label].SequenceEqual("PRIVATE KEY"))
        {
            return null;
        }

        // Exactly one block: anything that looks like another PEM block makes the value ambiguous.
        if (PemEncoding.TryFind(text[fields.Location.End..], out _))
        {
            return null;
        }

        // Decode straight from the span: the key material never becomes a managed string of its own.
        var base64 = text[fields.Base64Data];
        var buffer = new byte[base64.Length];
        if (!Convert.TryFromBase64Chars(base64, buffer, out var written))
        {
            CryptographicOperations.ZeroMemory(buffer);
            return null;
        }

        var der = buffer.AsSpan(0, written).ToArray();
        CryptographicOperations.ZeroMemory(buffer);
        return der;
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
