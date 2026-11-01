using System.Text.Json.Nodes;
using Auth.Api.Features;
using Auth.Api.Features.AccountDeletion;
using Auth.Api.Hosting;
using Auth.UnitTests.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;

namespace Auth.UnitTests.Security;

/// <summary>
/// The deletion confirmation e-mail has no door (FEAT-012 T9, negative space only): no route, no OpenAPI path or schema, no response field that
/// shows pending confirmations or says whether a mail is coming. The authorization of the existing deletion endpoint is covered by FEAT-010.
/// </summary>
public sealed class DeletionConfirmationExposureTests : IAsyncLifetime
{
    private const string DeletionPath = "/api/auth/me/deletion";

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
        _app.MapAuthHealthChecks();
        mappedDataSources.AddRange(((IEndpointRouteBuilder)_app).DataSources);
        _endpoints = TestApp.Endpoints(_app);

        var provider = _app.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        var document = await provider.GetOpenApiDocumentAsync(TestContext.Current.CancellationToken);
        var json = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_0, TestContext.Current.CancellationToken);
        _document = JsonNode.Parse(json)!;
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S11")]
    public void NoRoute_OfTheAuthHost_MentionsConfirmations()
    {
        // The e-mail verification routes of FEAT-013 are a separate feature (own tests); this guard is about the deletion confirmation.
        var routes = _endpoints.Select(endpoint => endpoint.RoutePattern.RawText ?? string.Empty)
            .Where(route => !route.Contains("email-verification", StringComparison.Ordinal))
            .ToList();

        routes.ShouldNotBeEmpty();
        routes.ShouldNotContain(route => route.Contains("confirm", StringComparison.OrdinalIgnoreCase));
        routes.ShouldNotContain(route => route.Contains("mail", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-2/S2")]
    public void TheDeletionRoutes_AreStillExactlyTheTwoOfFeature010_AndNoNewEndpointWasAdded()
    {
        var deletion = _endpoints.Where(endpoint => endpoint.RoutePattern.RawText!.Contains("deletion", StringComparison.OrdinalIgnoreCase)).ToList();

        deletion.Select(endpoint => endpoint.RoutePattern.RawText).Distinct().ShouldBe([DeletionPath]);
        deletion.SelectMany(endpoint => endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods).Order().ShouldBe(["GET", "POST"]);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-2/S2")]
    public void OpenApi_HasNoPathAndNoSchemaForConfirmations()
    {
        var paths = _document["paths"]!.AsObject().Select(pair => pair.Key).Where(path => !path.Contains("email-verification", StringComparison.Ordinal)).ToList();
        var schemas = _document["components"]?["schemas"]?.AsObject().Select(pair => pair.Key).ToList() ?? [];

        paths.ShouldNotContain(path => path.Contains("confirm", StringComparison.OrdinalIgnoreCase) || path.Contains("mail", StringComparison.OrdinalIgnoreCase));
        schemas.ShouldNotContain(schema => schema.Contains("DeletionConfirmation", StringComparison.OrdinalIgnoreCase)
            || schema.Contains("Pending", StringComparison.OrdinalIgnoreCase) && schema.Contains("Confirm", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S11")]
    public void TheDeletionResponseContract_IsUnchanged_AndSaysNothingAboutAMail()
    {
        typeof(DeleteAccountResponse).GetProperties().Select(property => property.Name).ShouldBe(["DeletedAt", "DataErasure"], ignoreOrder: true);

        var schemas = _document["components"]!["schemas"]!.AsObject();
        var response = schemas.Single(pair => pair.Key.Contains("DeleteAccountResponse", StringComparison.Ordinal)).Value!;
        response["properties"]!.AsObject().Select(pair => pair.Key).ShouldBe(["deletedAt", "dataErasure"], ignoreOrder: true);

        var example = _document["paths"]![DeletionPath]!["post"]!["responses"]!["200"]!["content"]!["application/json"]!["examples"]!["Example"]!["value"]!;
        example.AsObject().Select(pair => pair.Key).ShouldBe(["deletedAt", "dataErasure"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S11")]
    public void ThePostDescription_HasTheNewSentence_ButNoAddressAndNoGuaranteeOfAMail()
    {
        var description = _document["paths"]![DeletionPath]!["post"]!["description"]!.GetValue<string>();

        description.ShouldContain("If the account has a confirmed e-mail address, one confirmation e-mail is sent after Main confirms the erasure; the address is kept only for that send (at most 24 hours after the erasure completed).");
        description.ShouldNotContain("@");
        description.ShouldNotContain("you will receive", Case.Insensitive);
        AccountDeletionEndpoints.Route.ShouldBe("/deletion");
    }
}
