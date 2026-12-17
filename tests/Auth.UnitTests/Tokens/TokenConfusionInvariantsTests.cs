using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.Erasure;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.Tokens;

/// <summary>
/// SEC-F10A-03: the Auth-side invariants that Main's token-confusion protection rests on. (a) the service token has exactly one internal
/// audience; (b) a user token never carries it or the erase scope; (c) the service token is minted by the dispatcher only (see
/// <c>NoPiiInErasureLogsTests</c>); (d) the shared key and key id are safe only because of (a) to (c), and a token of one kind never validates as the other.
/// </summary>
public sealed class TokenConfusionInvariantsTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);

    private readonly ConfigurationSigningKeyProvider _keys = TestSigningKeys.Provider();
    private readonly FakeTimeProvider _time = new(_now);

    public void Dispose() => _keys.Dispose();

    private string UserToken(params string[] roles)
    {
        var user = new AppUser { Id = TestPrincipals.AnnaId, Email = "anna.k@example.com", UserName = "anna.k@example.com", SecurityStamp = "stamp" };
        return new AccessTokenIssuer(Options.Create(TestSigningKeys.Options()), _keys, _time).Issue(user, roles).Value;
    }

    private string ServiceToken() =>
        new ServiceTokenIssuer(Options.Create(TestSigningKeys.Options()), Options.Create(ErasureTestOptions.Valid()), _keys, _time).IssueErasureToken(TestPrincipals.AnnaId);

    private async Task<bool> ValidatesAsync(string token, string audience)
    {
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = TestSigningKeys.Issuer,
            ValidAudience = audience,
            IssuerSigningKeys = _keys.ValidationKeys,
            ValidTypes = ["at+jwt"],
            ValidateLifetime = false,
        });
        return result.IsValid;
    }

    [Theory]
    [InlineData("User")]
    [InlineData("Moderator")]
    [InlineData("Admin")]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void UserToken_NeverCarriesTheInternalAudienceTheEraseScopeOrAnEraseTarget(string role)
    {
        var jwt = new JsonWebToken(UserToken(RoleNames.User, role));

        jwt.Audiences.ShouldBe(["aianimalfind-api"]);
        jwt.Audiences.ShouldNotContain(ErasureTestOptions.InternalAudience);
        jwt.Claims.Select(claim => claim.Type).ShouldNotContain("scope");
        jwt.Claims.Select(claim => claim.Type).ShouldNotContain("erase_user");
        jwt.Claims.Select(claim => claim.Value).ShouldNotContain("users.erase");
        jwt.Subject.ShouldBe(TestPrincipals.AnnaId.ToString("D"));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public async Task ATokenOfOneKind_NeverValidatesAsTheOther_EvenWithTheSameKeyAndKeyId()
    {
        var user = UserToken(RoleNames.User, RoleNames.Admin);
        var service = ServiceToken();

        new JsonWebToken(user).Kid.ShouldBe(new JsonWebToken(service).Kid, "the same key and kid are shared on purpose");

        (await ValidatesAsync(user, "aianimalfind-api")).ShouldBeTrue();
        (await ValidatesAsync(service, ErasureTestOptions.InternalAudience)).ShouldBeTrue();
        (await ValidatesAsync(user, ErasureTestOptions.InternalAudience)).ShouldBeFalse("a user token must not pass Main's internal scheme");
        (await ValidatesAsync(service, "aianimalfind-api")).ShouldBeFalse("a service token must not pass the user scheme");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void ServiceToken_SubjectIsNotAGuid_SoItCanNeverEqualAUserSubject()
    {
        var subject = new JsonWebToken(ServiceToken()).Subject;

        Guid.TryParse(subject, out _).ShouldBeFalse();
        subject.ShouldBe("service:auth");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void ServiceToken_HasNoEmailAndNoRoleEvenForAnAdminTarget()
    {
        var jwt = new JsonWebToken(ServiceToken());

        jwt.Claims.Select(claim => claim.Type).ShouldNotContain("email");
        jwt.Claims.Select(claim => claim.Type).ShouldNotContain("role");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void TheServiceTokenIssuer_IsNotRegisteredAsAnythingUserCallable()
    {
        var methods = typeof(IServiceTokenIssuer).GetMethods();

        // FEAT-040 added the read-only removal check; each method takes the one user the token is for and returns a string.
        methods.Select(method => method.Name).ShouldBe(["IssueErasureToken", "IssueRemovalCheckToken"], ignoreOrder: true);
        methods.ShouldAllBe(method => method.ReturnType == typeof(string));
        methods.ShouldAllBe(method => method.GetParameters().Length == 1 && method.GetParameters()[0].ParameterType == typeof(Guid));
    }
}
