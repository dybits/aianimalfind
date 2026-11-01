using System.Text.Json.Nodes;
using Auth.Api.Features;
using Auth.Api.Features.EmailVerification;
using Auth.Api.Features.Register;
using Auth.Api.Hosting;
using Auth.Infrastructure.EmailVerification;
using Auth.UnitTests.Hosting;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.OpenApi;

namespace Auth.UnitTests.Security;

/// <summary>
/// Guards of e-mail verification (FEAT-013 T10): no door that lists, counts or reads tokens, no stat endpoint, and a complete journey (register,
/// resend, confirm, sign in) after which nothing that was logged contains the address, the token, its hash or the link. Plus the in-memory flow:
/// confirm makes the next access token verified without revoking any session.
/// </summary>
public sealed class EmailVerificationExposureTests : IAsyncLifetime
{
    private const string Email = "anna.k@example.com";

    private readonly AuthFlowFixture _flow = new();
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

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        _flow.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string TokenOf(AIAnimalFind.Email.EmailMessage mail) => mail.Text.Split("token=")[1].Split('\n')[0].Trim();

    // ---- exposure -----------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-5/S2")]
    public void NoRoute_ListsCountsOrReadsVerificationTokens_AndNoneIsUnderInternal()
    {
        var routes = _endpoints.Select(endpoint => (Route: endpoint.RoutePattern.RawText!, Methods: endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? []))
            .Where(item => item.Route.Contains("verification", StringComparison.OrdinalIgnoreCase))
            .ToList();

        routes.Select(item => item.Route).Order().ShouldBe(["/api/auth/email-verification/confirm", "/api/auth/me/email-verification"]);
        routes.SelectMany(item => item.Methods).ShouldBe(["POST", "POST"], "no GET (list, count, read) exists");
        _endpoints.Select(endpoint => endpoint.RoutePattern.RawText!).ShouldNotContain(route => route.Contains("/internal", StringComparison.OrdinalIgnoreCase)
            && route.Contains("verif", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-5/S2")]
    public void OpenApi_HasNoCounterStatOrTokenListingEndpoint_AndNoTokenSchema()
    {
        var paths = _document["paths"]!.AsObject().Select(pair => pair.Key).ToList();
        var schemas = _document["components"]?["schemas"]?.AsObject().Select(pair => pair.Key).ToList() ?? [];

        paths.ShouldNotContain(path => path.Contains("stat", StringComparison.OrdinalIgnoreCase) || path.Contains("count", StringComparison.OrdinalIgnoreCase) || path.Contains("metric", StringComparison.OrdinalIgnoreCase));
        paths.Count(path => path.Contains("verification", StringComparison.Ordinal)).ShouldBe(2);
        schemas.ShouldNotContain(schema => schema.Contains("VerificationToken", StringComparison.OrdinalIgnoreCase) || schema.Contains("EmailVerificationStat", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S6")]
    public void TheRegisterResponse_OnlyGainsTheOutcomeWord_NoLinkNoTokenNoCounter()
    {
        typeof(RegisterResponse).GetProperties().Select(property => property.Name).ShouldBe(["Id", "Email", "Roles", "CreatedAt", "VerificationEmail"], ignoreOrder: true);
        Enum.GetNames<VerificationEmailOutcome>().ShouldBe(["Sent", "NotSent"]);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S6")]
    public void TheConfirmEndpoint_TakesTheTokenOnlyInTheBody()
    {
        var confirm = _endpoints.Single(endpoint => endpoint.RoutePattern.RawText == "/api/auth/email-verification/confirm");

        confirm.RoutePattern.Parameters.ShouldBeEmpty("the token is never part of the route");
        typeof(ConfirmEmailVerificationRequest).GetProperties().Select(property => property.Name).ShouldBe(["Token"]);
        _document["paths"]!["/api/auth/email-verification/confirm"]!["post"]!["parameters"].ShouldBeNull("no query or header parameter carries the token");
    }

    // ---- the journey --------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Privacy")]
    public async Task Journey_RegisterResendConfirmSignIn_LogsNeitherAddressTokenHashNorLink()
    {
        await _flow.RegisterAsync(Email);
        var firstToken = TokenOf(_flow.SentMail.Single());
        _flow.Time.Advance(TimeSpan.FromSeconds(90));
        var userId = _flow.Identity.Store.Users.Single().Id;
        (await _flow.Verification.IssueAsync(userId, EmailVerificationOrigin.Resend, Ct)).Status.ShouldBe(EmailVerificationIssueStatus.Sent);
        var secondToken = TokenOf(_flow.SentMail.Last());
        _flow.Time.Advance(TimeSpan.FromSeconds(10));
        (await _flow.Verification.IssueAsync(userId, EmailVerificationOrigin.Resend, Ct)).Status.ShouldBe(EmailVerificationIssueStatus.Cooldown);
        (await _flow.Verification.ConfirmAsync(firstToken, Ct)).ShouldBe(EmailVerificationConfirmResult.NoLongerValid);
        (await _flow.Verification.ConfirmAsync("not-a-token", Ct)).ShouldBe(EmailVerificationConfirmResult.Invalid);
        (await _flow.Verification.ConfirmAsync(secondToken, Ct)).ShouldBe(EmailVerificationConfirmResult.Verified);
        (await _flow.Verification.ConfirmAsync(secondToken, Ct)).ShouldBe(EmailVerificationConfirmResult.AlreadyVerified);
        await _flow.LoginAsync(Email);

        var secrets = new List<string> { Email, "anna.k", firstToken, secondToken, "verify-email?token" };
        secrets.Add(Convert.ToHexString(EmailVerificationTokenHasher.HashToken(firstToken)));
        secrets.Add(Convert.ToHexString(EmailVerificationTokenHasher.HashToken(secondToken)));
        secrets.Add(Convert.ToBase64String(EmailVerificationTokenHasher.HashToken(secondToken)));

        foreach (var record in _flow.Audit.Logs.GetSnapshot().Where(record => record.Id.Id is >= 1801 and <= 1804 or >= 3801 and <= 3812))
        {
            var texts = new List<string> { record.Message, record.Exception?.ToString() ?? string.Empty };
            texts.AddRange((record.StructuredState ?? []).Select(pair => pair.Value ?? string.Empty));
            texts.AddRange(record.Scopes.Select(scope => scope?.ToString() ?? string.Empty));
            foreach (var secret in secrets)
            {
                texts.ShouldAllBe(text => !text.Contains(secret, StringComparison.OrdinalIgnoreCase), $"event {record.Id.Id} must not contain a secret");
            }
        }

        _flow.Audit.Logs.GetSnapshot().Any(record => record.Id.Id == 1802).ShouldBeTrue("the verification itself is audited");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-5/S1")]
    public async Task Metrics_CarryOnlyTheFixedTagKeys()
    {
        using var issued = _flow.Audit.Collect("auth.email_verification.issued");
        using var confirmed = _flow.Audit.Collect("auth.email_verification.confirmed");
        using var refused = _flow.Audit.Collect("auth.email_verification.resend_refused");
        await _flow.RegisterAsync(Email);
        var userId = _flow.Identity.Store.Users.Single().Id;
        await _flow.Verification.IssueAsync(userId, EmailVerificationOrigin.Resend, Ct);
        await _flow.Verification.ConfirmAsync(TokenOf(_flow.SentMail.Single()), Ct);

        issued.GetMeasurementSnapshot().Count.ShouldBe(1);
        confirmed.GetMeasurementSnapshot().Count.ShouldBe(1);
        refused.GetMeasurementSnapshot().Count.ShouldBe(1);
        string[] allowed = ["origin", "outcome", "result", "reason"];
        foreach (var measurement in issued.GetMeasurementSnapshot().Concat(confirmed.GetMeasurementSnapshot()).Concat(refused.GetMeasurementSnapshot()))
        {
            measurement.Tags.Keys.ShouldAllBe(key => allowed.Contains(key));
            measurement.Tags.Values.Select(value => value?.ToString()).ShouldAllBe(value => value != null && !value.Contains("example.test", StringComparison.Ordinal) && !value.Contains('@', StringComparison.Ordinal));
        }
    }

    // ---- flows (in-memory, Moq-free where the real services are used) -----------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public async Task Flow_RegisterConfirmLogin_GivesAVerifiedToken_AndNoRefreshSessionIsRevoked()
    {
        await _flow.RegisterAsync(Email);
        var before = await _flow.LoginAsync(Email);
        new JsonWebToken(before.AccessToken).GetPayloadValue<bool>("email_verified").ShouldBeFalse();
        var token = TokenOf(_flow.SentMail.Single());

        (await _flow.Verification.ConfirmAsync(token, Ct)).ShouldBe(EmailVerificationConfirmResult.Verified);

        var after = await _flow.LoginAsync(Email);
        new JsonWebToken(after.AccessToken).GetPayloadValue<bool>("email_verified").ShouldBeTrue();
        (await _flow.RefreshStatusAsync(before.RefreshToken)).ShouldBe(200, "the session that existed before the confirmation still works");
        var refreshed = await _flow.RefreshAsync(after.RefreshToken);
        new JsonWebToken(refreshed.AccessToken).GetPayloadValue<bool>("email_verified").ShouldBeTrue("a refresh reflects the current state");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S6")]
    public async Task Flow_MeReportsTheStateOfTheAccount()
    {
        await _flow.RegisterAsync(Email);
        var tokens = await _flow.LoginAsync(Email);
        var principal = TestPrincipals.Authenticated(Guid.Parse(new JsonWebToken(tokens.AccessToken).Subject), Email, "User");

        var unverified = (await _flow.Me.HandleAsync(principal, Ct)).Result.ShouldBeOfType<Ok<Auth.Api.Features.CurrentUser.MeResponse>>().Value!;
        await _flow.Verification.ConfirmAsync(TokenOf(_flow.SentMail.Single()), Ct);
        var verified = (await _flow.Me.HandleAsync(principal, Ct)).Result.ShouldBeOfType<Ok<Auth.Api.Features.CurrentUser.MeResponse>>().Value!;

        unverified.EmailVerified.ShouldBeFalse();
        verified.EmailVerified.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S4")]
    public async Task Flow_ARegistrationForAnAddressOfAnUnverifiedAccount_SendsNothingAndChangesNothing()
    {
        await _flow.RegisterAsync(Email);
        var mailsBefore = _flow.SentMail.Count;
        var rowsBefore = _flow.VerificationStore.Rows.Count;

        var result = await _flow.Register.HandleAsync(new RegisterRequest(Email.ToUpperInvariant(), "Another-Pass-77"), Ct);

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(409);
        _flow.SentMail.Count.ShouldBe(mailsBefore);
        _flow.VerificationStore.Rows.Count.ShouldBe(rowsBefore);
        _flow.Identity.Store.Users.Single().EmailConfirmed.ShouldBeFalse();
    }
}
