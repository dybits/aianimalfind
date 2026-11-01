using Auth.Api.Features.Logout;
using Auth.Infrastructure.Identity;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Auth.UnitTests.Security;

/// <summary>
/// Runs the whole journey (register, failed and successful login, refresh, refresh reuse, logout) through the real
/// handlers and services, then checks that nothing that was logged by any component contains a secret.
/// </summary>
public sealed class SensitiveDataLoggingTests : IDisposable
{
    private const string Email = "anna.k@example.com";
    private const string WrongPassword = "Not-The-Password-1";

    private readonly AuthFlowFixture _flow = new();

    public void Dispose() => _flow.Dispose();

    private static IEnumerable<string> Texts(FakeLogRecord record)
    {
        yield return record.Message;
        yield return record.Exception?.ToString() ?? string.Empty;
        foreach (var pair in record.StructuredState ?? [])
        {
            yield return pair.Value ?? string.Empty;
        }

        foreach (var scope in record.Scopes)
        {
            yield return scope?.ToString() ?? string.Empty;
        }
    }

    private async Task<(List<string> Secrets, string PasswordHash)> RunJourneyAsync()
    {
        var secrets = new List<string> { AuthFlowFixture.Password, WrongPassword, TestSigningKeys.ActivePrivatePem, "PRIVATE KEY" };
        secrets.AddRange(TestSigningKeys.ActivePrivatePem.Split('\n').Where(line => line.Length > 20));

        await _flow.RegisterAsync(Email);
        var passwordHash = _flow.Identity.Store.Users.Single().PasswordHash!;

        await _flow.Login.HandleAsync(new Auth.Api.Features.Login.LoginRequest(Email, WrongPassword), TestContext.Current.CancellationToken);
        await _flow.Login.HandleAsync(new Auth.Api.Features.Login.LoginRequest("nobody@example.com", WrongPassword), TestContext.Current.CancellationToken);

        var first = await _flow.LoginAsync(Email);
        var second = await _flow.RefreshAsync(first.RefreshToken);
        await _flow.RefreshStatusAsync(first.RefreshToken);

        var third = await _flow.LoginAsync(Email);
        var principal = TestPrincipals.Authenticated(Guid.Parse(new JsonWebToken(third.AccessToken).Subject), Email, RoleNames.User);
        await _flow.Logout.HandleAsync(new LogoutRequest(third.RefreshToken), principal, TestContext.Current.CancellationToken);

        foreach (var tokens in new[] { first, second, third })
        {
            secrets.Add(tokens.AccessToken);
            secrets.Add(tokens.RefreshToken);
        }

        return (secrets, passwordHash);
    }

    [Fact]
    [Trait("AC", "US-5/S6")]
    public async Task Journey_AnyLogRecord_ContainsNoPasswordTokenKeyOrHash()
    {
        var (secrets, passwordHash) = await RunJourneyAsync();
        secrets.Add(passwordHash);

        var records = _flow.Audit.Logs.GetSnapshot();

        records.ShouldNotBeEmpty();
        foreach (var record in records)
        {
            foreach (var text in Texts(record))
            {
                foreach (var secret in secrets)
                {
                    text.ShouldNotContain(secret, customMessage: $"event {record.Id.Id} leaked a secret");
                }
            }
        }
    }

    [Fact]
    [Trait("AC", "US-5/S6")]
    public async Task Journey_AnyLogRecord_NeverContainsTheFullEmailAddress()
    {
        await RunJourneyAsync();

        foreach (var record in _flow.Audit.Logs.GetSnapshot())
        {
            Texts(record).ShouldAllBe(text => !text.Contains(Email, StringComparison.OrdinalIgnoreCase) && !text.Contains("nobody@example.com", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    [Trait("AC", "US-12/S2")]
    public async Task Journey_AnyLogRecord_ContainsNoPrivateKeyMaterial()
    {
        await RunJourneyAsync();

        foreach (var record in _flow.Audit.Logs.GetSnapshot())
        {
            Texts(record).ShouldAllBe(text => !text.Contains("PRIVATE KEY", StringComparison.Ordinal) && !text.Contains("BEGIN", StringComparison.Ordinal));
        }
    }

    [Fact]
    [Trait("AC", "BR-11")]
    public async Task Journey_Audit_RecordsEveryEventWithAMaskedEmailOrAUserId()
    {
        await RunJourneyAsync();

        var ids = _flow.Audit.AuditRecords.Select(record => record.Id.Id).ToList();

        ids.ShouldBe([1001, 1801, 1102, 1102, 1101, 1201, 1203, 1101, 1301]);
        _flow.Audit.AuditRecords.Where(record => record.Id.Id is 1001 or 1101 or 1102)
            .ShouldAllBe(record => record.Message.Contains("***", StringComparison.Ordinal));
        _flow.Audit.AuditRecords.ShouldAllBe(record => record.Message.Contains(AuditHarness.ClientIp, StringComparison.Ordinal));
    }
}
