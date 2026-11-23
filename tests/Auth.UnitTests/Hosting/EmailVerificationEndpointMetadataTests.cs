using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Threading.RateLimiting;
using Auth.Api.Features;
using Auth.Api.Features.EmailVerification;
using Auth.Api.Hosting;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;

namespace Auth.UnitTests.Hosting;

/// <summary>
/// The declared contract of the two e-mail verification endpoints (FEAT-013 T9): anonymous confirm and authenticated resend, rate limits,
/// no-store, body cap, validation marker, the generated OpenAPI 3.0 document with an example for every status, and the rate-limit partitions.
/// </summary>
public sealed class EmailVerificationEndpointMetadataTests : IAsyncLifetime
{
    private const string ConfirmRoute = "/api/auth/email-verification/confirm";
    private const string ResendRoute = "/api/auth/me/email-verification";

    private WebApplication _app = null!;
    private List<RouteEndpoint> _endpoints = [];
    private JsonNode _document = null!;

    public async ValueTask InitializeAsync()
    {
        var mappedDataSources = new List<EndpointDataSource>();
        _app = TestApp.Create(Environments.Development, services =>
        {
            services.AddAuthOpenApi();
            services.AddAuthHealthChecks();
            services.AddSingleton<EndpointDataSource>(_ => new CompositeEndpointDataSource(mappedDataSources));
        });
        _app.MapAuthEndpoints();
        mappedDataSources.AddRange(((IEndpointRouteBuilder)_app).DataSources);
        _endpoints = TestApp.Endpoints(_app);

        var provider = _app.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        var document = await provider.GetOpenApiDocumentAsync(TestContext.Current.CancellationToken);
        _document = JsonNode.Parse(await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_0, TestContext.Current.CancellationToken))!;
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    private RouteEndpoint Endpoint(string route) => _endpoints.Single(endpoint => endpoint.RoutePattern.RawText == route);

    private JsonNode Operation(string path) => _document["paths"]![path]!["post"]!;

    // ---- endpoint metadata --------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public void Confirm_IsAnonymousOnPurpose_WithTheReasonInItsDescription_PostOnly()
    {
        var metadata = Endpoint(ConfirmRoute).Metadata;

        metadata.GetMetadata<IAllowAnonymous>().ShouldNotBeNull();
        metadata.GetOrderedMetadata<IAuthorizeData>().ShouldBeEmpty();
        metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["POST"]);
        var description = metadata.GetMetadata<IEndpointDescriptionMetadata>()!.Description;
        description.ShouldContain("AllowAnonymous on purpose");
        description.ShouldContain("credential");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public void Resend_RequiresTheAuthenticatedPolicy_AndIsNotAnonymous_PostOnly()
    {
        var metadata = Endpoint(ResendRoute).Metadata;

        metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ShouldBe([AuthPolicies.Authenticated]);
        metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
        metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["POST"]);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-3/S6")]
    [InlineData(ConfirmRoute, "email-verification-confirm")]
    [InlineData(ResendRoute, "email-verification-resend")]
    public void Endpoint_UsesItsRateLimitPolicy_NoStore_BodyCap_AndTraceId(string route, string policy)
    {
        var metadata = Endpoint(route).Metadata;

        metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldNotBeNull().PolicyName.ShouldBe(policy);
        metadata.GetMetadata<NoStoreMetadata>().ShouldNotBeNull();
        metadata.GetMetadata<BodyLimitMetadata>().ShouldNotBeNull().MaxBytes.ShouldBe(1024);
        metadata.GetMetadata<ProblemTraceIdMetadata>().ShouldNotBeNull();
        metadata.GetMetadata<IEndpointSummaryMetadata>()!.Summary.ShouldNotBeNullOrWhiteSpace();
        metadata.GetMetadata<ITagsMetadata>()!.Tags.ShouldBe(["EmailVerification"]);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S4")]
    public void Confirm_ValidatesTheBodyBeforeTheHandler()
    {
        Endpoint(ConfirmRoute).Metadata.GetMetadata<ValidatedBodyMetadata>().ShouldNotBeNull().RequestType.ShouldBe(typeof(ConfirmEmailVerificationRequest));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public void Routes_HaveNoIdAnywhere_NoSecondVerbAndNothingListsOrCountsTokens()
    {
        _endpoints.Where(endpoint => endpoint.RoutePattern.RawText!.Contains("email-verification", StringComparison.Ordinal))
            .ShouldAllBe(endpoint => endpoint.RoutePattern.Parameters.Count == 0);
        _endpoints.Select(endpoint => endpoint.RoutePattern.RawText!).Where(route => route.Contains("email-verification", StringComparison.Ordinal))
            .Order().ShouldBe([ConfirmRoute, ResendRoute]);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public async Task Resend_AuthorizationMatrix_AnyRoleOfASignedInCallerIsAllowed_AnonymousIsNot()
    {
        await using var provider = TestAuthorization.Provider(TestPrincipals.DatabaseMatchingTheTokens());
        var authorization = provider.GetRequiredService<IAuthorizationService>();
        var policy = Endpoint(ResendRoute).Metadata.GetOrderedMetadata<IAuthorizeData>().Single().Policy!;

        var results = new Dictionary<string, bool>();
        foreach (var (name, principal) in TestPrincipals.All())
        {
            results[name] = (await authorization.AuthorizeAsync(principal, null, policy)).Succeeded;
        }

        results.ShouldBe(new Dictionary<string, bool>
        {
            ["anonymous"] = false,
            ["user"] = true,
            ["other user"] = true,
            ["moderator"] = true,
            ["admin"] = true,
        });
    }

    // ---- rate limits ----------------------------------------------------------------------------------------------------------

    private static DefaultHttpContext ContextFor(ClaimsPrincipal? user, string ip = "203.0.113.1")
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        if (user is not null)
        {
            context.User = user;
        }

        return context;
    }

    private static int Permitted(RateLimitPartition<string> partition, int attempts)
    {
        using var limiter = partition.Factory(partition.PartitionKey);
        var permitted = 0;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            using var lease = limiter.AttemptAcquire();
            if (lease.IsAcquired)
            {
                permitted++;
            }
        }

        return permitted;
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S4")]
    public void ConfirmLimit_TwentyPerFifteenMinutesPerClientIp_NotPerToken()
    {
        var options = new RateLimitingOptions();
        var first = RateLimitPolicies.CreateEmailVerificationConfirm(ContextFor(null, "203.0.113.1"), options);
        var signedInSameIp = RateLimitPolicies.CreateEmailVerificationConfirm(ContextFor(TestPrincipals.User(), "203.0.113.1"), options);
        var otherIp = RateLimitPolicies.CreateEmailVerificationConfirm(ContextFor(null, "198.51.100.9"), options);

        options.EmailVerificationConfirm.PermitLimit.ShouldBe(20);
        options.EmailVerificationConfirm.Window.ShouldBe(TimeSpan.FromMinutes(15));
        Permitted(first, 40).ShouldBe(20);
        signedInSameIp.PartitionKey.ShouldBe(first.PartitionKey);
        otherIp.PartitionKey.ShouldNotBe(first.PartitionKey);
        first.PartitionKey.ShouldStartWith("203.0.113");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public void ResendLimit_TenPerFifteenMinutesPerSub_FallsBackToTheIp()
    {
        var options = new RateLimitingOptions();
        var fromHome = RateLimitPolicies.CreateEmailVerificationResend(ContextFor(TestPrincipals.User(), "203.0.113.1"), options);
        var fromPhone = RateLimitPolicies.CreateEmailVerificationResend(ContextFor(TestPrincipals.User(), "198.51.100.9"), options);
        var other = RateLimitPolicies.CreateEmailVerificationResend(ContextFor(TestPrincipals.OtherUser(), "203.0.113.1"), options);
        var anonymous = RateLimitPolicies.CreateEmailVerificationResend(ContextFor(TestPrincipals.Anonymous(), "198.51.100.9"), options);

        options.EmailVerificationResend.PermitLimit.ShouldBe(10);
        Permitted(fromHome, 30).ShouldBe(10);
        fromHome.PartitionKey.ShouldBe("sub:" + TestPrincipals.AnnaId.ToString("D"));
        fromPhone.PartitionKey.ShouldBe(fromHome.PartitionKey);
        other.PartitionKey.ShouldNotBe(fromHome.PartitionKey);
        anonymous.PartitionKey.ShouldStartWith("ip:");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public void RuleFor_KnowsTheTwoNewPolicies_AndTheyAreRegisteredByName()
    {
        var options = new RateLimitingOptions();

        RateLimitPolicies.RuleFor(RateLimitPolicies.EmailVerificationConfirm, options).ShouldBeSameAs(options.EmailVerificationConfirm);
        RateLimitPolicies.RuleFor(RateLimitPolicies.EmailVerificationResend, options).ShouldBeSameAs(options.EmailVerificationResend);
        RateLimitPolicies.EmailVerificationConfirm.ShouldBe("email-verification-confirm");
        RateLimitPolicies.EmailVerificationResend.ShouldBe("email-verification-resend");
    }

    // ---- OpenAPI ----------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/NFR-OpenApi")]
    public void Document_IsOpenApi3_AndHasBothPathsWithOnePostEach()
    {
        _document["openapi"]!.GetValue<string>().ShouldStartWith("3.0");
        _document["paths"]![ConfirmRoute]!.AsObject().Select(pair => pair.Key).ShouldBe(["post"]);
        _document["paths"]![ResendRoute]!.AsObject().Select(pair => pair.Key).ShouldBe(["post"]);
    }

    [Theory]
    [Trait("AC", "FEAT-013/NFR-OpenApi")]
    [InlineData(ConfirmRoute, "ConfirmEmailVerification")]
    [InlineData(ResendRoute, "ResendEmailVerification")]
    public void Operation_HasSummaryLongDescriptionAndTheTag(string path, string operationId)
    {
        var operation = Operation(path);

        operation["operationId"]!.GetValue<string>().ShouldBe(operationId);
        operation["summary"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        operation["description"]!.GetValue<string>().Length.ShouldBeGreaterThan(300);
        operation["tags"]!.AsArray().Select(tag => tag!.GetValue<string>()).ShouldBe(["EmailVerification"]);
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Security")]
    public void BearerSecurity_IsOnTheResendOperationOnly()
    {
        Operation(ResendRoute)["security"]!.AsArray().Count.ShouldBe(1);
        Operation(ResendRoute)["security"]![0]!.AsObject().Select(pair => pair.Key).ShouldBe(["Bearer"]);
        (Operation(ConfirmRoute)["security"] is JsonArray s && s.Any(r => r is JsonObject o && o.ContainsKey("Bearer"))).ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-013/NFR-OpenApi")]
    [InlineData(ConfirmRoute, new[] { "400", "410", "413", "415", "429", "503" })]
    [InlineData(ResendRoute, new[] { "401", "413", "429", "503" })]
    public void EveryErrorStatus_HasADescriptionAndAProblemExample(string path, string[] statuses)
    {
        var responses = Operation(path)["responses"]!.AsObject();

        foreach (var status in statuses)
        {
            responses[status]!["description"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace($"{path} {status}");
            var examples = responses[status]!["content"]!["application/problem+json"]!["examples"]!.AsObject();
            examples.ShouldNotBeEmpty($"{path} {status}");
            examples.Select(example => example.Value!["value"]!["status"]!.GetValue<int>())
                .ShouldAllBe(code => code == int.Parse(status, CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S2")]
    public void Confirm_GoneAndBadRequest_ShowTheSpecificLinkExamples()
    {
        var gone = Operation(ConfirmRoute)["responses"]!["410"]!["content"]!["application/problem+json"]!["examples"]!.AsObject();
        var bad = Operation(ConfirmRoute)["responses"]!["400"]!["content"]!["application/problem+json"]!["examples"]!.AsObject();

        gone["VerificationLinkExpired"].ShouldNotBeNull();
        gone["VerificationLinkNoLongerValid"].ShouldNotBeNull();
        bad["VerificationLinkInvalid"]!["value"]!["type"]!.GetValue<string>().ShouldEndWith("/verification-link-invalid");
        bad["ValidationFailed"].ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S2")]
    public void Resend_TooManyRequests_ShowsCooldownAndHourlyLimitWithRetryAt_AndRetryAfterHeader()
    {
        var response = Operation(ResendRoute)["responses"]!["429"]!;
        var examples = response["content"]!["application/problem+json"]!["examples"]!.AsObject();

        examples["VerificationResendCooldown"]!["value"]!["retryAt"]!.GetValue<string>().ShouldStartWith("2026-");
        examples["VerificationResendHourlyLimit"]!["value"]!["retryAt"]!.GetValue<string>().ShouldStartWith("2026-");
        response["headers"]!["Retry-After"].ShouldNotBeNull();
        Operation(ResendRoute)["responses"]!["503"]!["headers"]!["Retry-After"].ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-OpenApi")]
    public void SuccessExamples_AreClearlyFake_AndResendHas202And200()
    {
        var request = Operation(ConfirmRoute)["requestBody"]!["content"]!["application/json"]!["examples"]!["Example"]!["value"]!;
        var confirm = Operation(ConfirmRoute)["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["Example"]!["value"]!;
        var resend = Operation(ResendRoute)["responses"]!["202"]!["content"]!["application/json"]!["examples"]!["Example"]!["value"]!;

        request["token"]!.GetValue<string>().ShouldBe(new string('A', 43));
        confirm["result"]!.GetValue<string>().ShouldBe("Verified");
        resend["result"]!.GetValue<string>().ShouldBe("Sent");
        Operation(ResendRoute)["responses"]!["200"].ShouldNotBeNull();
        _document.ToJsonString().ShouldNotContain("Bearer eyJ");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S1")]
    public void RegisterAndMe_SchemasCarryTheNewFields()
    {
        var schemas = _document["components"]!["schemas"]!.AsObject();
        var register = schemas.Single(pair => pair.Key.Contains("RegisterResponse", StringComparison.Ordinal)).Value!;
        var me = schemas.Single(pair => pair.Key.Contains("MeResponse", StringComparison.Ordinal)).Value!;

        register["properties"]!.AsObject().ContainsKey("verificationEmail").ShouldBeTrue();
        me["properties"]!.AsObject().ContainsKey("emailVerified").ShouldBeTrue();
        _document["paths"]!["/api/auth/register"]!["post"]!["responses"]!["201"]!["content"]!["application/json"]!["examples"]!["Example"]!["value"]!["verificationEmail"]!
            .GetValue<string>().ShouldBe("Sent");
        _document["paths"]!["/api/auth/me"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["Example"]!["value"]!["emailVerified"]!
            .GetValue<bool>().ShouldBeTrue();
        _document["paths"]!["/api/auth/register"]!["post"]!["description"]!.GetValue<string>().ShouldContain("verificationEmail");
    }
}
