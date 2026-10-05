using System.Text.Json;
using Auth.Api.Features.Jwks;
using Auth.UnitTests.TestSupport;

namespace Auth.UnitTests.Features.Jwks;

public sealed class JwksHandlerTests
{
    private static readonly string[] _privateParameters = ["d", "p", "q", "dp", "dq", "qi", "D", "P", "Q", "DP", "DQ", "InverseQ"];

    [Fact]
    [Trait("AC", "US-12/S1")]
    public void Handle_ActiveKey_PublishesOneRs256SigningKeyWithItsId()
    {
        using var keys = TestSigningKeys.Provider();

        var response = new JwksHandler(keys).Handle().Value.ShouldNotBeNull();

        var key = response.Keys.ShouldHaveSingleItem();
        key.Kty.ShouldBe("RSA");
        key.Use.ShouldBe("sig");
        key.Alg.ShouldBe("RS256");
        key.Kid.ShouldBe(keys.KeyId);
        key.N.ShouldNotBeNullOrEmpty();
        key.E.ShouldBe("AQAB");
    }

    [Fact]
    [Trait("AC", "US-12/S1")]
    public void Handle_RotationInProgress_PublishesTheActiveAndTheAdditionalKey()
    {
        using var keys = TestSigningKeys.Provider(
            TestSigningKeys.ActivePrivatePem,
            TestSigningKeys.PublicPemOf(TestSigningKeys.RotationPrivatePem));

        var response = new JwksHandler(keys).Handle().Value.ShouldNotBeNull();

        response.Keys.Count.ShouldBe(2);
        response.Keys.Select(key => key.Kid).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "US-12/S2")]
    public void Serialize_PublishedDocument_ContainsOnlyPublicKeyMembers()
    {
        using var keys = TestSigningKeys.Provider(
            TestSigningKeys.ActivePrivatePem,
            TestSigningKeys.PublicPemOf(TestSigningKeys.RotationPrivatePem));

        var json = JsonSerializer.Serialize(new JwksHandler(keys).Handle().Value, JsonSerializerOptions.Web);

        using var document = JsonDocument.Parse(json);
        document.RootElement.EnumerateObject().Select(property => property.Name).ShouldBe(["keys"]);
        foreach (var key in document.RootElement.GetProperty("keys").EnumerateArray())
        {
            key.EnumerateObject().Select(property => property.Name).ShouldBe(["kty", "use", "alg", "kid", "n", "e"], ignoreOrder: true);
            foreach (var name in _privateParameters)
            {
                key.TryGetProperty(name, out _).ShouldBeFalse();
            }
        }

        json.ShouldNotContain("PRIVATE");
    }
}
