using System.Security.Cryptography;
using System.Text.Json;
using Gateway.Api.Hosting;

namespace Gateway.UnitTests;

/// <summary>Authorization at the edge: the token rules and the policy of every protected route.</summary>
public sealed class GatewayAuthorizationTests
{
    private const string Id = "2f0c6c0e-6f0f-4c55-9d0a-5d0c3b6a7e11";

    [Theory]
    [InlineData("GET", "/api/auth/me")]
    [InlineData("GET", "/api/auth/users")]
    [InlineData("POST", "/api/listings")]
    [InlineData("PUT", "/api/listings/" + Id)]
    [InlineData("DELETE", "/api/listings/" + Id)]
    [InlineData("GET", "/api/listings/" + Id + "/matches")]
    [InlineData("GET", "/api/listings/" + Id + "/chip-matches")]
    [InlineData("POST", "/api/listings/" + Id + "/matches/" + Id + "/dismissal")]
    [InlineData("DELETE", "/api/listings/" + Id + "/matches/" + Id + "/dismissal")]
    [InlineData("GET", "/api/moderation/listings/" + Id + "/matches")]
    [InlineData("GET", "/api/my/listings")]
    [InlineData("POST", "/api/contact-requests")]
    [InlineData("GET", "/api/moderation/reports")]
    public async Task Protected_route_without_a_token_is_401_and_not_proxied(string method, string path)
    {
        await using var host = GatewayTestHost.Create();

        var response = await host.SendAsync(method, path);

        response.Status.ShouldBe(401);
        response.Cluster.ShouldBeNull();
        response.Headers["WWW-Authenticate"].ShouldBe("Bearer");
        response.Headers["Cache-Control"].ShouldBe("no-store");
    }

    [Theory]
    [InlineData("User", "GET", "/api/moderation/reports", 403)]
    [InlineData("User", "POST", "/api/moderation/listings/" + Id + "/remove", 403)]
    [InlineData("User", "GET", "/api/moderation/listings/" + Id + "/matches", 403)]
    [InlineData("Moderator", "GET", "/api/moderation/listings/" + Id + "/matches", 200)]
    [InlineData("User", "GET", "/api/auth/users", 403)]
    [InlineData("Moderator", "GET", "/api/moderation/reports", 200)]
    [InlineData("Moderator", "POST", "/api/moderation/listings/" + Id + "/remove", 200)]
    [InlineData("Moderator", "GET", "/api/auth/users", 403)]
    [InlineData("Moderator", "PUT", "/api/auth/users/" + Id + "/roles/Moderator", 403)]
    [InlineData("Admin", "GET", "/api/moderation/reports", 200)]
    [InlineData("Admin", "GET", "/api/auth/users", 200)]
    [InlineData("Admin", "PUT", "/api/auth/users/" + Id + "/roles/Moderator", 200)]
    public async Task Role_routes_follow_the_role_of_the_token(string role, string method, string path, int expected)
    {
        await using var host = GatewayTestHost.Create();

        var response = await host.SendAsync(method, path, host.Token([role]));

        response.Status.ShouldBe(expected);
        (response.Cluster is not null).ShouldBe(expected == 200);
        if (expected == 403)
        {
            response.Headers["Cache-Control"].ShouldBe("no-store");
        }
    }

    [Fact]
    public async Task A_token_with_several_roles_passes_when_one_of_them_fits()
    {
        await using var host = GatewayTestHost.Create();

        var response = await host.SendAsync("GET", "/api/moderation/reports", host.Token(["User", "Moderator"]));

        response.Status.ShouldBe(200);
    }

    [Theory]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("internal-audience")]
    [InlineData("type")]
    [InlineData("expired")]
    [InlineData("other-key")]
    [InlineData("unknown-kid")]
    [InlineData("garbage")]
    [InlineData("unsigned")]
    public async Task A_token_the_services_would_refuse_is_refused_at_the_gateway(string defect)
    {
        await using var host = GatewayTestHost.Create();
        using var otherKey = RSA.Create(2048);

        var token = defect switch
        {
            "issuer" => host.Token(issuer: "https://evil.example"),
            "audience" => host.Token(audience: "another-api"),
            "internal-audience" => host.Token(audience: "aianimalfind-main-internal"),
            "type" => host.Token(type: "JWT"),
            "expired" => host.Token(expires: DateTime.UtcNow.AddMinutes(-10)),
            "other-key" => host.Token(signingKey: otherKey),
            "unknown-kid" => host.Token(keyId: "another-key", signingKey: otherKey),
            "garbage" => "not-a-token",
            _ => Unsigned(host.Token()),
        };

        var response = await host.SendAsync("GET", "/api/my/listings", token);

        response.Status.ShouldBe(401);
        response.Cluster.ShouldBeNull();

        // No reason is given: not in the header, not in a body.
        response.Headers["WWW-Authenticate"].ShouldBe("Bearer");
        response.Body.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_invalid_token_on_an_open_route_is_passed_on_for_the_service_to_judge()
    {
        await using var host = GatewayTestHost.Create();

        var response = await host.SendAsync("GET", "/api/listings/" + Id, host.Token(expires: DateTime.UtcNow.AddMinutes(-10)));

        response.Status.ShouldBe(200);
        response.Cluster.ShouldBe("main");
    }

    [Fact]
    public async Task When_the_keys_cannot_be_fetched_a_protected_route_is_503_not_401()
    {
        await using var host = GatewayTestHost.Create(keysAvailable: false);

        var response = await host.SendAsync("GET", "/api/my/listings", host.Token());

        response.Status.ShouldBe(503);
        response.Cluster.ShouldBeNull();
        response.Headers["Retry-After"].ShouldBe("30");
        response.Headers["Cache-Control"].ShouldBe("no-store");

        using var problem = JsonDocument.Parse(response.Body);
        problem.RootElement.GetProperty("status").GetInt32().ShouldBe(503);
        problem.RootElement.GetProperty("type").GetString().ShouldBe("https://aianimalfind.dev/problems/auth-keys-unavailable");
        problem.RootElement.GetProperty("traceId").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task When_the_keys_cannot_be_fetched_an_open_route_still_works()
    {
        await using var host = GatewayTestHost.Create(keysAvailable: false);

        var withToken = await host.SendAsync("GET", "/api/listings", host.Token());
        var withoutToken = await host.SendAsync("POST", "/api/auth/login");

        withToken.Status.ShouldBe(200);
        withoutToken.Status.ShouldBe(200);
    }

    [Fact]
    public async Task When_the_keys_cannot_be_fetched_a_request_without_a_token_is_still_401()
    {
        await using var host = GatewayTestHost.Create(keysAvailable: false);

        var response = await host.SendAsync("GET", "/api/my/listings");

        response.Status.ShouldBe(401);
    }

    [Fact]
    public void Validation_rules_are_the_ones_of_the_services()
    {
        var parameters = GatewayAuthentication.CreateValidationParameters(new GatewayJwtOptions
        {
            Issuer = GatewayTestHost.Issuer,
            Audience = GatewayTestHost.Audience,
            ClockSkew = TimeSpan.FromSeconds(30),
        });

        parameters.ValidIssuer.ShouldBe(GatewayTestHost.Issuer);
        parameters.ValidAudience.ShouldBe(GatewayTestHost.Audience);
        parameters.ValidAlgorithms.ShouldBe(["RS256"]);
        parameters.ValidTypes.ShouldBe(["at+jwt"]);
        parameters.ClockSkew.ShouldBe(TimeSpan.FromSeconds(30));
        parameters.ValidateIssuer.ShouldBeTrue();
        parameters.ValidateAudience.ShouldBeTrue();
        parameters.ValidateLifetime.ShouldBeTrue();
        parameters.RequireExpirationTime.ShouldBeTrue();
        parameters.RequireSignedTokens.ShouldBeTrue();
        parameters.ValidateIssuerSigningKey.ShouldBeTrue();
        parameters.TryAllIssuerSigningKeys.ShouldBeFalse();
        parameters.NameClaimType.ShouldBe("sub");
        parameters.RoleClaimType.ShouldBe("role");
    }

    [Fact]
    public void Keys_unavailable_is_recognised_through_wrapping_exceptions()
    {
        var state = new AuthKeysState();
        var wrapped = new InvalidOperationException("IDX20803", new AuthKeysUnavailableException("x"));

        GatewayAuthentication.IsKeysUnavailable(wrapped, state).ShouldBeTrue();
        GatewayAuthentication.IsKeysUnavailable(new InvalidOperationException("other"), state).ShouldBeFalse();
        GatewayAuthentication.IsKeysUnavailable(null, state).ShouldBeFalse();
    }

    [Fact]
    public void Key_not_found_is_an_outage_only_before_the_first_key_set_was_read()
    {
        var state = new AuthKeysState();
        var notFound = new Microsoft.IdentityModel.Tokens.SecurityTokenSignatureKeyNotFoundException("IDX10500");

        GatewayAuthentication.IsKeysUnavailable(notFound, state).ShouldBeTrue();

        state.MarkLoaded();

        // With keys in hand an unknown key id is a bad token: 401, not 503.
        GatewayAuthentication.IsKeysUnavailable(notFound, state).ShouldBeFalse();
        GatewayAuthentication.IsKeysUnavailable(new Microsoft.IdentityModel.Tokens.SecurityTokenExpiredException("x"), new AuthKeysState()).ShouldBeFalse();
    }

    /// <summary>The same header and payload with <c>alg: none</c> and no signature.</summary>
    private static string Unsigned(string token)
    {
        var parts = token.Split('.');
        var header = Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Encode("""{"alg":"none","typ":"at+jwt"}""");
        return $"{header}.{parts[1]}.";
    }
}
