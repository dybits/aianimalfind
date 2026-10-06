using Microsoft.Extensions.Configuration;

namespace Auth.UnitTests.TestSupport;

/// <summary>An in-memory stand-in for the Key Vault configuration provider, seeded with given key/value pairs.</summary>
internal sealed class FakeVaultConfigurationProvider : ConfigurationProvider
{
    private readonly IReadOnlyDictionary<string, string?> _values;

    public FakeVaultConfigurationProvider(IReadOnlyDictionary<string, string?> values)
    {
        _values = values;
    }

    public override void Load()
    {
        foreach (var (key, value) in _values)
        {
            Data[key] = value;
        }
    }
}

/// <summary>The configuration source of <see cref="FakeVaultConfigurationProvider"/>.</summary>
internal sealed class FakeVaultConfigurationSource : IConfigurationSource
{
    private readonly IReadOnlyDictionary<string, string?> _values;

    public FakeVaultConfigurationSource(IReadOnlyDictionary<string, string?> values)
    {
        _values = values;
    }

    public IConfigurationProvider Build(IConfigurationBuilder builder) => new FakeVaultConfigurationProvider(_values);
}
