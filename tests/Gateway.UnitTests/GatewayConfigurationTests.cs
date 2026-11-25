using Gateway.Api.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Configuration;

namespace Gateway.UnitTests;

/// <summary>The shipped configuration, the start-up checks and the option validators.</summary>
public sealed class GatewayConfigurationTests
{
    [Fact]
    public async Task The_shipped_development_configuration_is_valid()
    {
        await using var host = GatewayTestHost.Create();

        Should.NotThrow(() => host.Services.EnsureGatewayConfigurationIsValid());
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public async Task Shipped_configuration_binds_AttemptTimeout_110s()
    {
        await using var host = GatewayTestHost.Create();

        host.Services.GetRequiredService<IOptions<GatewayResilienceOptions>>().Value.AttemptTimeout.ShouldBe(TimeSpan.FromSeconds(110));
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public async Task Shipped_clusters_have_ActivityTimeout_115s()
    {
        await using var host = GatewayTestHost.Create();
        var clusters = host.Services.GetRequiredService<IProxyConfigProvider>().GetConfig().Clusters;

        clusters.Select(cluster => cluster.ClusterId).Order(StringComparer.Ordinal).ShouldBe(["auth", "main"]);
        foreach (var cluster in clusters)
        {
            cluster.HttpRequest.ShouldNotBeNull();
            cluster.HttpRequest!.ActivityTimeout.ShouldBe(TimeSpan.FromSeconds(115));
            cluster.Destinations.ShouldNotBeNull();
            cluster.Destinations!.Count.ShouldBeGreaterThan(0);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1")]
    public void Timeout_layers_are_ordered()
    {
        // Web waits 120 s (ColdStartOptions.MaxWait default, see the Web ColdStart tests): attempt < activity < Web.
        var webMaxWait = TimeSpan.FromSeconds(120);
        var attempt = new GatewayResilienceOptions().AttemptTimeout;
        var activity = TimeSpan.FromSeconds(115);

        attempt.ShouldBe(TimeSpan.FromSeconds(110));
        attempt.ShouldBeLessThan(activity);
        activity.ShouldBeLessThan(webMaxWait);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S3")]
    public void JwksFetchTimeout_is_30s() =>
        AuthJwksDocumentRetriever.FetchTimeout.ShouldBe(TimeSpan.FromSeconds(30));

    [Fact]
    public async Task Every_shipped_route_names_a_policy_a_limiter_and_an_api_path()
    {
        await using var host = GatewayTestHost.Create();
        var config = host.Services.GetRequiredService<IProxyConfigProvider>().GetConfig();

        config.Routes.Select(route => route.RouteId).Order(StringComparer.Ordinal).ShouldBe(
        [
            "auth-me", "auth-public", "auth-users",
            "main-contact-requests", "main-listing-chip-matches", "main-listing-matches", "main-listings-read", "main-listings-write", "main-moderation", "main-my",
        ]);

        foreach (var route in config.Routes)
        {
            GatewayPolicies.Known.ShouldContain(route.AuthorizationPolicy!);
            GatewayRateLimiting.Known.ShouldContain(route.RateLimiterPolicy!);
            route.Match.Path!.ShouldStartWith("/api/");

            // Auth routes use the lower limit, Main routes the general one.
            route.RateLimiterPolicy.ShouldBe(route.ClusterId == "auth" ? GatewayRateLimiting.Auth : GatewayRateLimiting.General);
        }

        // Exactly two routes are open to callers without a token.
        config.Routes.Where(route => route.AuthorizationPolicy == GatewayPolicies.Anonymous).Select(route => route.RouteId)
            .Order(StringComparer.Ordinal).ShouldBe(["auth-public", "main-listings-read"]);
    }

    [Fact]
    public void Without_the_environment_settings_the_start_is_refused_with_key_names_only()
    {
        // appsettings.json alone: no Jwt values and no clusters (they belong to the environment).
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddGateway(GatewayTestHost.ShippedConfiguration(development: false));
        using var app = builder.Build() as IDisposable;
        var services = ((WebApplication)app!).Services;

        var exception = Should.Throw<OptionsValidationException>(services.EnsureGatewayConfigurationIsValid);

        GatewayStartupFailure.TryDescribe(exception, out var message).ShouldBeTrue();
        message.ShouldContain("Jwt:Issuer is required.");
        message.ShouldContain("Jwt:Audience is required.");
        message.ShouldContain("Jwt:JwksUrl is required.");
    }

    [Fact]
    public async Task Routes_without_clusters_stop_the_start()
    {
        var settings = new Dictionary<string, string?>
        {
            ["ReverseProxy:Clusters:main:Destinations:main-1:Address"] = "http://localhost:5301/",
        };
        await using var host = GatewayTestHost.Create(settings);

        var exception = Should.Throw<GatewayConfigurationException>(host.Services.EnsureGatewayConfigurationIsValid);

        exception.Message.ShouldContain("ReverseProxy:Clusters:main:Destinations:main-1:Address must be an absolute https URL");
        exception.Message.ShouldNotContain("5301");
        GatewayStartupFailure.TryDescribe(exception, out var message).ShouldBeTrue();
        message.ShouldBe(exception.Message);
    }

    [Fact]
    public void Guard_names_every_defect_of_a_route()
    {
        RouteConfig[] routes =
        [
            new() { RouteId = "no-policy", ClusterId = "main", RateLimiterPolicy = GatewayRateLimiting.General, Match = new RouteMatch { Path = "/api/x" } },
            new() { RouteId = "default-policy", ClusterId = "main", AuthorizationPolicy = "default", RateLimiterPolicy = GatewayRateLimiting.General, Match = new RouteMatch { Path = "/api/x" } },
            new() { RouteId = "no-limiter", ClusterId = "main", AuthorizationPolicy = GatewayPolicies.Admin, Match = new RouteMatch { Path = "/api/x" } },
            new() { RouteId = "limiter-off", ClusterId = "main", AuthorizationPolicy = GatewayPolicies.Admin, RateLimiterPolicy = "disable", Match = new RouteMatch { Path = "/api/x" } },
            new() { RouteId = "internal", ClusterId = "main", AuthorizationPolicy = GatewayPolicies.Admin, RateLimiterPolicy = GatewayRateLimiting.General, Match = new RouteMatch { Path = "/internal/{**rest}" } },
            new() { RouteId = "catch-all", ClusterId = "main", AuthorizationPolicy = GatewayPolicies.Admin, RateLimiterPolicy = GatewayRateLimiting.General, Match = new RouteMatch { Path = "/{**rest}" } },
            new() { RouteId = "hosts-only", ClusterId = "main", AuthorizationPolicy = GatewayPolicies.Admin, RateLimiterPolicy = GatewayRateLimiting.General, Match = new RouteMatch { Hosts = ["example.test"] } },
            new() { RouteId = "no-cluster", ClusterId = "other", AuthorizationPolicy = GatewayPolicies.Admin, RateLimiterPolicy = GatewayRateLimiting.General, Match = new RouteMatch { Path = "/api/x" } },
        ];
        ClusterConfig[] clusters =
        [
            new() { ClusterId = "main", Destinations = new Dictionary<string, DestinationConfig> { ["d"] = new() { Address = "https://main.test/" } } },
            new() { ClusterId = "empty" },
        ];

        var failures = ProxyConfigurationGuard.Validate(routes, clusters);

        failures.ShouldContain(failure => failure.StartsWith("ReverseProxy:Routes:no-policy:AuthorizationPolicy must be one of: admin, anonymous, authenticated, staff."));
        failures.ShouldContain(failure => failure.StartsWith("ReverseProxy:Routes:default-policy:AuthorizationPolicy"));
        failures.ShouldContain(failure => failure.StartsWith("ReverseProxy:Routes:no-limiter:RateLimiterPolicy must be one of: gateway-auth, gateway-general."));
        failures.ShouldContain(failure => failure.StartsWith("ReverseProxy:Routes:limiter-off:RateLimiterPolicy"));
        failures.ShouldContain("ReverseProxy:Routes:internal:Match:Path must start with /api/.");
        failures.ShouldContain("ReverseProxy:Routes:catch-all:Match:Path must start with /api/.");
        failures.ShouldContain("ReverseProxy:Routes:hosts-only:Match:Path must start with /api/.");
        failures.ShouldContain("ReverseProxy:Routes:no-cluster:ClusterId names a cluster that is not configured.");
        failures.ShouldContain("ReverseProxy:Clusters:empty:Destinations has no destination.");
        failures.Count.ShouldBe(9);
    }

    [Fact]
    public void Guard_refuses_an_empty_route_table()
    {
        ProxyConfigurationGuard.Validate([], []).ShouldBe(["ReverseProxy:Routes has no route."]);
        Should.Throw<GatewayConfigurationException>(() => ProxyConfigurationGuard.EnsureValid(new EmptyConfig()));
    }

    [Theory]
    [InlineData("https://localhost:7101/", true)]
    [InlineData("https://auth.internal/", true)]
    [InlineData("http://localhost:5101/", false)]
    [InlineData("https://localhost:7101/api", false)]
    [InlineData("https://user:pw@localhost:7101/", false)]
    [InlineData("https://localhost:7101/?a=b", false)]
    [InlineData("https://localhost:7101/#x", false)]
    [InlineData("localhost:7101", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Destination_address_must_be_a_plain_https_origin(string? address, bool expected) =>
        ProxyConfigurationGuard.IsValidAddress(address).ShouldBe(expected);

    [Fact]
    public void Jwt_options_validator_names_the_keys_and_no_values()
    {
        var validator = new GatewayJwtOptionsValidator();

        validator.Validate(null, new GatewayJwtOptions
        {
            Issuer = "https://localhost:7101",
            Audience = "aianimalfind-api",
            JwksUrl = "https://localhost:7101/.well-known/jwks.json",
        }).Succeeded.ShouldBeTrue();

        var result = validator.Validate(null, new GatewayJwtOptions
        {
            Issuer = "http://insecure.example",
            Audience = " ",
            JwksUrl = "https://user:secret@auth.example/.well-known/jwks.json",
            ClockSkew = TimeSpan.FromMinutes(6),
        });

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldBe(
        [
            "Jwt:Issuer must be an absolute https URL.",
            "Jwt:Audience is required.",
            "Jwt:JwksUrl must be an absolute https URL without credentials, query or fragment.",
            "Jwt:ClockSkew must be between 0 and 5 minutes.",
        ]);
    }

    [Fact]
    public void Rate_limiting_options_validator_checks_both_rules()
    {
        var validator = new GatewayRateLimitingOptionsValidator();

        validator.Validate(null, new GatewayRateLimitingOptions()).Succeeded.ShouldBeTrue();

        var result = validator.Validate(null, new GatewayRateLimitingOptions
        {
            General = new GatewayRateLimitRule { PermitLimit = 0, Window = TimeSpan.Zero, Segments = 0 },
            Auth = null!,
        });

        result.Failures.ShouldBe(
        [
            "RateLimiting:General:PermitLimit must be at least 1.",
            "RateLimiting:General:Window must be between 1 second and 24 hours.",
            "RateLimiting:General:Segments must be between 1 and 60.",
            "RateLimiting:Auth is required.",
        ]);
    }

    [Fact]
    public void Shipped_limits_are_the_documented_defaults()
    {
        var options = GatewayTestHost.ShippedConfiguration().GetSection(GatewayRateLimitingOptions.SectionName).Get<GatewayRateLimitingOptions>(
            binder => binder.BindNonPublicProperties = true)!;

        options.General.PermitLimit.ShouldBe(1200);
        options.Auth.PermitLimit.ShouldBe(300);
        options.General.Window.ShouldBe(TimeSpan.FromMinutes(1));
        options.Auth.Window.ShouldBe(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void Invalid_trusted_proxy_settings_stop_the_start()
    {
        var options = new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions();

        Should.Throw<GatewayConfigurationException>(() => ForwardedHeadersSetup.Configure(options, ["not-an-ip"], []))
            .Message.ShouldBe("ForwardedHeaders:KnownProxies contains an invalid IP address.");
        Should.Throw<GatewayConfigurationException>(() => ForwardedHeadersSetup.Configure(options, [], ["10.0.0.0/99"]))
            .Message.ShouldBe("ForwardedHeaders:KnownIPNetworks contains an invalid network in CIDR notation.");
    }

    [Fact]
    public void Configured_proxies_replace_the_loopback_default()
    {
        var options = new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions();

        ForwardedHeadersSetup.Configure(options, ["10.1.2.3"], ["10.2.0.0/16"]);

        options.ForwardLimit.ShouldBe(1);
        options.KnownProxies.Select(proxy => proxy.ToString()).ShouldBe(["10.1.2.3"]);
        options.KnownIPNetworks.Count.ShouldBe(1);
    }

    [Fact]
    public void Unknown_start_up_failures_are_not_described()
    {
        GatewayStartupFailure.TryDescribe(new InvalidOperationException("secret detail"), out var message).ShouldBeFalse();
        message.ShouldBeEmpty();
    }

    [Fact]
    public void Jwks_document_keeps_only_keys_with_an_id()
    {
        using var key = System.Security.Cryptography.RSA.Create(2048);

        AuthJwksRetriever.Parse(GatewayTestHost.Jwks(key, "k1")).SigningKeys.Select(k => k.KeyId).ShouldBe(["k1"]);
        Should.Throw<AuthKeysUnavailableException>(() => AuthJwksRetriever.Parse(GatewayTestHost.Jwks(key, string.Empty)));
        Should.Throw<AuthKeysUnavailableException>(() => AuthJwksRetriever.Parse("{\"keys\":[]}"));
        Should.Throw<AuthKeysUnavailableException>(() => AuthJwksRetriever.Parse("not json"));
    }

    private sealed class EmptyConfig : IProxyConfig
    {
        public IReadOnlyList<RouteConfig> Routes => [];

        public IReadOnlyList<ClusterConfig> Clusters => [];

        public Microsoft.Extensions.Primitives.IChangeToken ChangeToken { get; } =
            new Microsoft.Extensions.Primitives.CancellationChangeToken(CancellationToken.None);
    }
}
