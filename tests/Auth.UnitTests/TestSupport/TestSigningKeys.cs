using System.Security.Cryptography;
using Auth.Infrastructure.Tokens;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.TestSupport;

/// <summary>RSA keys generated in code for each test run. No key is ever committed or read from disk.</summary>
internal static class TestSigningKeys
{
    public const string Issuer = "https://auth.test";

    private static readonly Lazy<string> _active = new(() => Generate(2048));
    private static readonly Lazy<string> _foreign = new(() => Generate(2048));
    private static readonly Lazy<string> _rotation = new(() => Generate(2048));

    /// <summary>The key a test Auth instance signs with.</summary>
    public static string ActivePrivatePem => _active.Value;

    /// <summary>A key Auth does not know and does not publish.</summary>
    public static string ForeignPrivatePem => _foreign.Value;

    /// <summary>A second key used to test rotation.</summary>
    public static string RotationPrivatePem => _rotation.Value;

    public static string Generate(int bits)
    {
        using var rsa = RSA.Create(bits);
        return rsa.ExportPkcs8PrivateKeyPem();
    }

    public static string PublicPemOf(string privatePem)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privatePem);
        return rsa.ExportSubjectPublicKeyInfoPem();
    }

    public static JwtOptions Options(string? privatePem = null, params string[] additionalPublicPems) => new()
    {
        Issuer = Issuer,
        SigningKey = new SigningKeyOptions { PrivateKeyPem = privatePem ?? ActivePrivatePem },
        AdditionalPublicKeysPem = additionalPublicPems,
    };

    public static ConfigurationSigningKeyProvider Provider(string? privatePem = null, params string[] additionalPublicPems) =>
        new(Microsoft.Extensions.Options.Options.Create(Options(privatePem, additionalPublicPems)));
}
