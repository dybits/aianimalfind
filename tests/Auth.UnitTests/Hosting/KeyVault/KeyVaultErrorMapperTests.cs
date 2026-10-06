using System.Net.Sockets;
using Auth.Api.Hosting.KeyVault;
using Azure;
using Azure.Identity;

namespace Auth.UnitTests.Hosting.KeyVault;

/// <summary>SDK exceptions are constructed here; nothing contacts Azure. The sentinels must never reach a message.</summary>
public sealed class KeyVaultErrorMapperTests
{
    private const string Host = "kv-unit-test.vault.azure.net";
    private const string Sentinel = "SDK-MESSAGE-SENTINEL";
    // Built from pieces so that the repository-wide grep for JWT-shaped strings (README M16) stays clean.
    private const string FakeToken = "eyJ" + "hbGciOiJSUzI1NiJ9" + "." + "eyJ" + "zdWIiOiJ4In0" + "." + "signature";

    private static readonly string _sdkMessage = $"{Sentinel} {FakeToken} caller object id 00000000-0000-0000-0000-000000000000";

    private static KeyVaultStartupException Mapped(Exception exception)
    {
        var mapped = KeyVaultErrorMapper.Map(exception, Host).ShouldNotBeNull();
        mapped.InnerException.ShouldBeNull();
        mapped.Message.ShouldContain("KeyVault:Uri");
        mapped.Message.ShouldContain(Host);
        mapped.Message.ShouldNotContain(Sentinel);
        mapped.Message.ShouldNotContain("eyJ");
        mapped.Message.ShouldNotContain("00000000-0000");
        return mapped;
    }

    public static TheoryData<string, Func<Exception>, string> Cases => new()
    {
        { "403", () => new RequestFailedException(403, _sdkMessage, "Forbidden", null), "was denied (HTTP 403, Forbidden)" },
        { "401", () => new RequestFailedException(401, _sdkMessage, "Unauthorized", null), "was denied (HTTP 401, Unauthorized)" },
        { "status 0", () => new RequestFailedException(0, _sdkMessage), "is unreachable" },
        { "429", () => new RequestFailedException(429, _sdkMessage, "Throttled", null), "returned HTTP 429 (Throttled)" },
        { "503", () => new RequestFailedException(503, _sdkMessage, "ServiceUnavailable", null), "returned HTTP 503 (ServiceUnavailable)" },
        { "http request", () => new HttpRequestException(_sdkMessage), "is unreachable" },
        { "socket", () => new SocketException(10060), "is unreachable" },
        { "task canceled", () => new TaskCanceledException(_sdkMessage), "is unreachable" },
        { "timeout", () => new TimeoutException(_sdkMessage), "is unreachable" },
        { "credential unavailable", () => new CredentialUnavailableException(_sdkMessage), "Could not get an Azure token" },
        { "authentication failed", () => new AuthenticationFailedException(_sdkMessage), "Could not get an Azure token" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("AC", "FEAT-002/US-1/S5")]
    [Trait("AC", "FEAT-002/US-1/S8")]
    public void Map_KnownFailure_GivesTheExpectedValueFreeMessage(string name, Func<Exception> create, string expected)
    {
        _ = name;

        Mapped(create()).Message.ShouldContain(expected);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("AC", "FEAT-002/US-1/S5")]
    [Trait("AC", "FEAT-002/US-1/S8")]
    public void Map_KnownFailureWrappedInAggregateAndInvalidOperation_IsStillRecognised(string name, Func<Exception> create, string expected)
    {
        _ = name;
        var wrapped = new AggregateException(new InvalidOperationException(_sdkMessage, create()));

        Mapped(wrapped).Message.ShouldContain(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S5")]
    public void Map_AccessDeniedMessage_NamesTheRoleToAssign()
    {
        var message = Mapped(new RequestFailedException(403, _sdkMessage, "Forbidden", null)).Message;

        message.ShouldContain("Key Vault Secrets User");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S5")]
    public void Map_NotSignedIn_TellsToRunAzLogin()
    {
        var message = Mapped(new CredentialUnavailableException(_sdkMessage)).Message;

        message.ShouldContain("run 'az login");
        message.ShouldContain("Key Vault Secrets User");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Weird code with spaces and a secret SENTINEL")]
    [Trait("AC", "FEAT-002/US-1/S8")]
    public void Map_UnsafeOrMissingErrorCode_IsNotEchoed(string? errorCode)
    {
        var message = Mapped(new RequestFailedException(403, _sdkMessage, errorCode, null)).Message;

        message.ShouldContain("no error code");
        message.ShouldNotContain("SENTINEL");
    }

    [Fact]
    [Trait("AC", "FEAT-002/US-1/S5")]
    public void Map_UnknownException_IsNotMapped()
    {
        KeyVaultErrorMapper.Map(new FormatException(), Host).ShouldBeNull();
        KeyVaultErrorMapper.Map(new InvalidOperationException("x", new ArgumentException("y")), Host).ShouldBeNull();
    }

    [Fact]
    public void Map_DeeplyNestedKnownException_IsNotFoundBeyondTheDepthLimitButDoesNotHang()
    {
        Exception deep = new HttpRequestException();
        for (var i = 0; i < 50; i++)
        {
            deep = new InvalidOperationException("wrapper", deep);
        }

        KeyVaultErrorMapper.Map(deep, Host).ShouldBeNull();
    }
}
