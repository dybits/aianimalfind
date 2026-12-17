using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.Erasure;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.Tokens;

public sealed class ServiceTokenIssuerTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid _target = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly ConfigurationSigningKeyProvider _keys = TestSigningKeys.Provider();
    private readonly FakeTimeProvider _time = new(_now);

    public void Dispose() => _keys.Dispose();

    private ServiceTokenIssuer Issuer(Action<ErasureOptions>? configure = null)
    {
        var erasure = ErasureTestOptions.Valid();
        configure?.Invoke(erasure);
        return new ServiceTokenIssuer(Options.Create(TestSigningKeys.Options()), Options.Create(erasure), _keys, _time);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void IssueErasureToken_HasTheBindingClaims()
    {
        var jwt = new JsonWebToken(Issuer().IssueErasureToken(_target));

        jwt.Issuer.ShouldBe(TestSigningKeys.Issuer);
        jwt.Subject.ShouldBe("service:auth");
        jwt.GetPayloadValue<string>("scope").ShouldBe("users.erase");
        jwt.GetPayloadValue<string>("erase_user").ShouldBe(_target.ToString("D"));
        jwt.Id.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void IssueErasureToken_HasASingleInternalAudience_NeverTheUserAudience()
    {
        var token = Issuer().IssueErasureToken(_target);
        var jwt = new JsonWebToken(token);

        jwt.Audiences.ShouldBe([ErasureTestOptions.InternalAudience]);
        jwt.Audiences.ShouldNotContain("aianimalfind-api");

        // A single string "aud", not an array: the internal scheme validates one audience.
        Base64UrlEncoder.Decode(token.Split('.')[1]).ShouldContain($"\"aud\":\"{ErasureTestOptions.InternalAudience}\"");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void IssueErasureToken_LivesSixtySeconds_AsAnAccessTokenTypeWithTheSigningKeyId()
    {
        var jwt = new JsonWebToken(Issuer().IssueErasureToken(_target));

        new DateTimeOffset(jwt.IssuedAt).ShouldBe(_now);
        new DateTimeOffset(jwt.ValidFrom).ShouldBe(_now);
        new DateTimeOffset(jwt.ValidTo).ShouldBe(_now.AddSeconds(60));
        jwt.Typ.ShouldBe("at+jwt");
        jwt.Alg.ShouldBe("RS256");
        jwt.Kid.ShouldBe(_keys.KeyId);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void IssueErasureToken_CarriesNoEmailNoRoleAndNothingElse()
    {
        var jwt = new JsonWebToken(Issuer().IssueErasureToken(_target));

        jwt.Claims.Select(claim => claim.Type).Distinct()
            .ShouldBe(["iss", "aud", "sub", "scope", "erase_user", "jti", "iat", "nbf", "exp"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void IssueErasureToken_EveryCallHasItsOwnJtiAndItsOwnTarget()
    {
        var issuer = Issuer();
        var other = Guid.NewGuid();

        var first = new JsonWebToken(issuer.IssueErasureToken(_target));
        var second = new JsonWebToken(issuer.IssueErasureToken(_target));
        var third = new JsonWebToken(issuer.IssueErasureToken(other));

        new[] { first.Id, second.Id, third.Id }.Distinct().Count().ShouldBe(3);
        third.GetPayloadValue<string>("erase_user").ShouldBe(other.ToString("D"));
        first.GetPayloadValue<string>("erase_user").ShouldBe(_target.ToString("D"));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public async Task IssueErasureToken_SignatureVerifiesWithTheJwksKey_AndNotWithAnotherKey()
    {
        var token = Issuer().IssueErasureToken(_target);
        var handler = new JsonWebTokenHandler();

        var good = await handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = TestSigningKeys.Issuer,
            ValidAudience = ErasureTestOptions.InternalAudience,
            IssuerSigningKeys = _keys.ValidationKeys,
            ValidTypes = ["at+jwt"],
            ValidateLifetime = false,
        });
        using var foreign = TestSigningKeys.Provider(TestSigningKeys.ForeignPrivatePem);
        var bad = await handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = TestSigningKeys.Issuer,
            ValidAudience = ErasureTestOptions.InternalAudience,
            IssuerSigningKeys = foreign.ValidationKeys,
            ValidateLifetime = false,
        });
        var userAudience = await handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = TestSigningKeys.Issuer,
            ValidAudience = "aianimalfind-api",
            IssuerSigningKeys = _keys.ValidationKeys,
            ValidateLifetime = false,
        });

        good.IsValid.ShouldBeTrue();
        bad.IsValid.ShouldBeFalse();
        userAudience.IsValid.ShouldBeFalse("a service token must not pass the user scheme");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void IssueErasureToken_EmptyTarget_IsRefused()
    {
        Should.Throw<ArgumentException>(() => Issuer().IssueErasureToken(Guid.Empty));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void IssueErasureToken_UsesTheConfiguredSubjectAndLifetime()
    {
        var jwt = new JsonWebToken(Issuer(o =>
        {
            o.ServiceTokenSubject = "service:other";
            o.ServiceTokenLifetime = TimeSpan.FromSeconds(45);
        }).IssueErasureToken(_target));

        jwt.Subject.ShouldBe("service:other");
        new DateTimeOffset(jwt.ValidTo).ShouldBe(_now.AddSeconds(45));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S8")]
    public void TheIssuerContract_TakesOnlyTheEraseTarget_NoUserRoleOrEmail()
    {
        // FEAT-040 added the read-only removal check: still one Guid and nothing else, for each of the two methods.
        var methods = typeof(IServiceTokenIssuer).GetMethods();

        methods.Length.ShouldBe(2);
        methods.ShouldAllBe(method => method.GetParameters().Length == 1 && method.GetParameters()[0].ParameterType == typeof(Guid));
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void IssueRemovalCheckToken_HasTheBindingClaims_AndTheCheckScopeOnly()
    {
        var token = Issuer().IssueRemovalCheckToken(_target);
        var jwt = new JsonWebToken(token);

        jwt.Issuer.ShouldBe(TestSigningKeys.Issuer);
        jwt.Subject.ShouldBe("service:auth");
        jwt.GetPayloadValue<string>("scope").ShouldBe("users.removal-check");
        jwt.GetPayloadValue<string>("erase_user").ShouldBe(_target.ToString("D"));
        jwt.Id.ShouldNotBeNullOrWhiteSpace();
        jwt.Audiences.ShouldBe([ErasureTestOptions.InternalAudience]);
        Base64UrlEncoder.Decode(token.Split('.')[1]).ShouldNotContain("users.erase");
        jwt.Claims.Select(claim => claim.Type).ShouldNotContain("email");
        jwt.Claims.Select(claim => claim.Type).ShouldNotContain("role");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void TheTwoMethods_NeverCarryEachOthersScope()
    {
        var issuer = Issuer();

        new JsonWebToken(issuer.IssueErasureToken(_target)).GetPayloadValue<string>("scope").ShouldBe("users.erase");
        new JsonWebToken(issuer.IssueRemovalCheckToken(_target)).GetPayloadValue<string>("scope").ShouldBe("users.removal-check");
        ServiceTokenIssuer.ErasureScope.ShouldBe("users.erase");
        ServiceTokenIssuer.RemovalCheckScope.ShouldBe("users.removal-check");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S10")]
    public void IssueRemovalCheckToken_LivesSixtySeconds_HasAUniqueId_AndRefusesAnEmptyUser()
    {
        var issuer = Issuer();

        var first = new JsonWebToken(issuer.IssueRemovalCheckToken(_target));
        var second = new JsonWebToken(issuer.IssueRemovalCheckToken(_target));

        new DateTimeOffset(first.ValidFrom).ShouldBe(_now);
        new DateTimeOffset(first.ValidTo).ShouldBe(_now.AddSeconds(60));
        first.Id.ShouldNotBe(second.Id);
        first.Typ.ShouldBe("at+jwt");
        Should.Throw<ArgumentException>(() => issuer.IssueRemovalCheckToken(Guid.Empty));
    }
}
