namespace Gateway.UnitTests;

/// <summary>Routing: which requests reach which service, and which never leave the gateway.</summary>
public sealed class GatewayRoutingTests
{
    private const string Id = "2f0c6c0e-6f0f-4c55-9d0a-5d0c3b6a7e11";

    [Theory]
    [InlineData("POST", "/api/auth/login", "auth", "auth-public")]
    [InlineData("POST", "/api/auth/register", "auth", "auth-public")]
    [InlineData("POST", "/api/auth/refresh", "auth", "auth-public")]
    [InlineData("POST", "/api/auth/google", "auth", "auth-public")]
    [InlineData("GET", "/api/listings", "main", "main-listings-read")]
    [InlineData("GET", "/api/listings/" + Id, "main", "main-listings-read")]
    [InlineData("GET", "/api/listings/" + Id + "/photos/" + Id, "main", "main-listings-read")]
    public async Task Open_routes_reach_their_service_without_a_token(string method, string path, string cluster, string route)
    {
        await using var host = GatewayTestHost.Create();

        var response = await host.SendAsync(method, path);

        response.Status.ShouldBe(200);
        response.Cluster.ShouldBe(cluster);
        response.Route.ShouldBe(route);
    }

    [Theory]
    [InlineData("GET", "/api/auth/me", "auth", "auth-me")]
    [InlineData("POST", "/api/listings", "main", "main-listings-write")]
    [InlineData("PUT", "/api/listings/" + Id, "main", "main-listings-write")]
    [InlineData("DELETE", "/api/listings/" + Id, "main", "main-listings-write")]
    [InlineData("POST", "/api/listings/" + Id + "/close", "main", "main-listings-write")]
    [InlineData("POST", "/api/listings/" + Id + "/reports", "main", "main-listings-write")]
    [InlineData("GET", "/api/listings/" + Id + "/matches", "main", "main-listing-matches")]
    [InlineData("GET", "/api/listings/" + Id + "/chip-matches", "main", "main-listing-chip-matches")]
    [InlineData("POST", "/api/listings/" + Id + "/matches/" + Id + "/dismissal", "main", "main-listings-write")]
    [InlineData("DELETE", "/api/listings/" + Id + "/matches/" + Id + "/dismissal", "main", "main-listings-write")]
    [InlineData("GET", "/api/my/listings", "main", "main-my")]
    [InlineData("GET", "/api/my/contact-requests/summary", "main", "main-my")]
    [InlineData("POST", "/api/my/contact-requests/" + Id + "/accept", "main", "main-my")]
    [InlineData("POST", "/api/contact-requests", "main", "main-contact-requests")]
    public async Task Protected_routes_reach_their_service_with_a_user_token(string method, string path, string cluster, string route)
    {
        await using var host = GatewayTestHost.Create();

        var response = await host.SendAsync(method, path, host.Token());

        response.Status.ShouldBe(200);
        response.Cluster.ShouldBe(cluster);
        response.Route.ShouldBe(route);
    }

    [Theory]
    [InlineData("GET", "/internal/users/" + Id + "/erasure")]
    [InlineData("POST", "/internal/users/" + Id + "/erasure")]
    [InlineData("GET", "/.well-known/jwks.json")]
    [InlineData("GET", "/scalar")]
    [InlineData("GET", "/openapi/v1.json")]
    [InlineData("GET", "/dev/google-signin")]
    [InlineData("GET", "/api")]
    [InlineData("GET", "/api/unknown")]
    [InlineData("GET", "/")]
    public async Task Paths_outside_the_route_table_are_not_proxied(string method, string path)
    {
        await using var host = GatewayTestHost.Create();

        // An Admin token changes nothing: there is no route to authorize.
        var response = await host.SendAsync(method, path, host.Token(["Admin"]));

        response.Status.ShouldBe(404);
        response.Cluster.ShouldBeNull();
    }

    [Theory]
    [InlineData("PATCH")]
    [InlineData("OPTIONS")]
    public async Task Methods_the_listing_routes_do_not_name_are_not_proxied(string method)
    {
        await using var host = GatewayTestHost.Create();

        var response = await host.SendAsync(method, "/api/listings/" + Id, host.Token());

        response.Cluster.ShouldBeNull();
        response.Status.ShouldBe(405);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/alive")]
    public async Task Health_endpoints_of_the_gateway_answer_without_a_token(string path)
    {
        await using var host = GatewayTestHost.Create();

        var response = await host.SendAsync("GET", path);

        response.Status.ShouldBe(200);
        response.Body.ShouldBe("Healthy");
        response.Cluster.ShouldBeNull();
    }
}
