using System.Diagnostics.CodeAnalysis;
using Azure;
using Azure.Core;

namespace AIAnimalFind.Email.UnitTests;

/// <summary>A minimal <see cref="Response"/> with a status and headers, to build a <see cref="RequestFailedException"/> without any HTTP.</summary>
internal sealed class FakeResponse(int status, params (string Name, string Value)[] headers) : Response
{
    private readonly Dictionary<string, string> _headers = headers.ToDictionary(header => header.Name, header => header.Value, StringComparer.OrdinalIgnoreCase);

    public override int Status { get; } = status;

    public override string ReasonPhrase => "fake";

    public override Stream? ContentStream { get; set; }

    public override string ClientRequestId { get; set; } = "fake";

    public override void Dispose()
    {
    }

    protected override bool ContainsHeader(string name) => _headers.ContainsKey(name);

    protected override IEnumerable<HttpHeader> EnumerateHeaders() => _headers.Select(header => new HttpHeader(header.Key, header.Value));

    protected override bool TryGetHeader(string name, [NotNullWhen(true)] out string? value) => _headers.TryGetValue(name, out value);

    protected override bool TryGetHeaderValues(string name, [NotNullWhen(true)] out IEnumerable<string>? values)
    {
        if (_headers.TryGetValue(name, out var single))
        {
            values = [single];
            return true;
        }

        values = null;
        return false;
    }
}
