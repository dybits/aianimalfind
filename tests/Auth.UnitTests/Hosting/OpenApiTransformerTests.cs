using Auth.Api.Hosting.OpenApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Moq;

namespace Auth.UnitTests.Hosting;

public sealed class OpenApiTransformerTests
{
    private static OpenApiDocumentTransformerContext DocumentContext() => new()
    {
        DocumentName = "v1",
        DescriptionGroups = [],
        ApplicationServices = Mock.Of<IServiceProvider>(),
    };

    private static OpenApiOperationTransformerContext OperationContext(params object[] endpointMetadata) => new()
    {
        DocumentName = "v1",
        Description = new ApiDescription
        {
            ActionDescriptor = new ActionDescriptor { EndpointMetadata = endpointMetadata },
        },
        ApplicationServices = Mock.Of<IServiceProvider>(),
    };

    private static OpenApiOperation OperationWithProblemResponse(string statusCode) => new()
    {
        Responses = new OpenApiResponses
        {
            [statusCode] = new OpenApiResponse
            {
                Description = "Problem",
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    [ProblemResponseExamplesOperationTransformer.ProblemMediaType] = new OpenApiMediaType(),
                },
            },
        },
    };

    [Fact]
    [Trait("AC", "US-3/S2")]
    public async Task DocumentTransformer_Document_SetsTitleVersionAndBearerScheme()
    {
        var document = new OpenApiDocument { Info = new OpenApiInfo { Title = "Auth.Api | v1", Version = "1.0.0" } };

        await new AuthDocumentTransformer().TransformAsync(document, DocumentContext(), TestContext.Current.CancellationToken);

        document.Info.Title.ShouldBe("Auth.Api");
        document.Info.Version.ShouldBe("v1");
        var scheme = document.Components.ShouldNotBeNull().SecuritySchemes.ShouldNotBeNull()["Bearer"];
        scheme.Type.ShouldBe(SecuritySchemeType.Http);
        scheme.Scheme.ShouldBe("bearer");
        scheme.BearerFormat.ShouldBe("JWT");
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void RequiresAuthorization_AuthorizeDataWithoutAllowAnonymous_IsTrue()
    {
        BearerSecurityOperationTransformer.RequiresAuthorization([new AuthorizeAttribute()]).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void RequiresAuthorization_AllowAnonymousPresent_IsFalse()
    {
        BearerSecurityOperationTransformer.RequiresAuthorization([new AuthorizeAttribute(), new AllowAnonymousAttribute()]).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void RequiresAuthorization_NoMetadata_IsFalse()
    {
        BearerSecurityOperationTransformer.RequiresAuthorization([]).ShouldBeFalse();
        BearerSecurityOperationTransformer.RequiresAuthorization(null).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public async Task BearerTransformer_ProtectedOperation_AddsSecurityRequirementAnd401()
    {
        var operation = new OpenApiOperation();

        await new BearerSecurityOperationTransformer().TransformAsync(
            operation, OperationContext(new AuthorizeAttribute()), TestContext.Current.CancellationToken);

        operation.Security.ShouldNotBeNull().ShouldHaveSingleItem();
        operation.Responses.ShouldNotBeNull().ContainsKey("401").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public async Task BearerTransformer_AnonymousOperation_IsLeftUntouched()
    {
        var operation = new OpenApiOperation();

        await new BearerSecurityOperationTransformer().TransformAsync(
            operation, OperationContext(new AllowAnonymousAttribute()), TestContext.Current.CancellationToken);

        operation.Security.ShouldBeNull();
        (operation.Responses?.ContainsKey("401") ?? false).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public async Task BearerTransformer_Existing401Response_IsNotOverwritten()
    {
        var existing = new OpenApiResponse { Description = "custom" };
        var operation = new OpenApiOperation { Responses = new OpenApiResponses { ["401"] = existing } };

        await new BearerSecurityOperationTransformer().TransformAsync(
            operation, OperationContext(new AuthorizeAttribute()), TestContext.Current.CancellationToken);

        operation.Responses["401"].ShouldBeSameAs(existing);
    }

    [Theory]
    [InlineData("400")]
    [InlineData("401")]
    [InlineData("409")]
    [InlineData("413")]
    [InlineData("415")]
    [InlineData("429")]
    [Trait("AC", "US-3/S2")]
    public async Task ProblemExamplesTransformer_DeclaredProblemStatus_AddsNamedExample(string statusCode)
    {
        var operation = OperationWithProblemResponse(statusCode);

        await new ProblemResponseExamplesOperationTransformer().TransformAsync(
            operation, OperationContext(), TestContext.Current.CancellationToken);

        var mediaType = operation.Responses.ShouldNotBeNull()[statusCode].Content.ShouldNotBeNull()["application/problem+json"];
        var example = mediaType.Examples.ShouldNotBeNull().ShouldHaveSingleItem().Value;
        example.Value.ShouldNotBeNull();
        example.Value["status"]!.GetValue<int>().ShouldBe(int.Parse(statusCode, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public async Task ProblemExamplesTransformer_UndeclaredOrNonProblemResponses_AreIgnored()
    {
        var operation = new OpenApiOperation
        {
            Responses = new OpenApiResponses
            {
                ["200"] = new OpenApiResponse { Description = "OK" },
                ["400"] = new OpenApiResponse { Description = "No content" },
            },
        };

        await new ProblemResponseExamplesOperationTransformer().TransformAsync(
            operation, OperationContext(), TestContext.Current.CancellationToken);

        operation.Responses["200"].Content.ShouldBeNull();
        operation.Responses["400"].Content.ShouldBeNull();
    }
}
