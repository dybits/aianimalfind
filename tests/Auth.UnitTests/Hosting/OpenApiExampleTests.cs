using Auth.Api.Hosting.OpenApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Moq;

namespace Auth.UnitTests.Hosting;

public sealed class OpenApiExampleTests
{
    private static OpenApiOperationTransformerContext Context() => new()
    {
        DocumentName = "v1",
        Description = new Microsoft.AspNetCore.Mvc.ApiExplorer.ApiDescription
        {
            ActionDescriptor = new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor { EndpointMetadata = [] },
        },
        ApplicationServices = Mock.Of<IServiceProvider>(),
    };

    [Fact]
    [Trait("AC", "US-3/S2")]
    public async Task BearerTransformer_Added401_IsAProblemJsonResponseNotAnEmptyOne()
    {
        var operation = new OpenApiOperation();
        var context = new OpenApiOperationTransformerContext
        {
            DocumentName = "v1",
            Description = new Microsoft.AspNetCore.Mvc.ApiExplorer.ApiDescription
            {
                ActionDescriptor = new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor { EndpointMetadata = [new Microsoft.AspNetCore.Authorization.AuthorizeAttribute()] },
            },
            ApplicationServices = Mock.Of<IServiceProvider>(),
        };

        await new BearerSecurityOperationTransformer().TransformAsync(operation, context, TestContext.Current.CancellationToken);

        var content = operation.Responses.ShouldNotBeNull()["401"].Content.ShouldNotBeNull();
        content.ContainsKey("application/problem+json").ShouldBeTrue();
        content["application/problem+json"].Schema.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("Login", "401", "Invalid email or password.")]
    [InlineData("Refresh", "401", "Invalid refresh token.")]
    [InlineData("Register", "409", "An account with this email already exists.")]
    [Trait("AC", "US-3/S2")]
    public void ProblemExample_OperationSpecific_UsesTheRealDetailText(string operationId, string status, string detail)
    {
        var (_, _, value) = ProblemResponseExamplesOperationTransformer.Example(status, operationId);

        value["detail"]!.GetValue<string>().ShouldBe(detail);
        value["status"]!.GetValue<int>().ShouldBe(int.Parse(status, System.Globalization.CultureInfo.InvariantCulture));
        value["traceId"].ShouldNotBeNull();
    }

    [Theory]
    [InlineData("Register")]
    [InlineData("Login")]
    [Trait("AC", "US-3/S2")]
    public void ProblemExample_ValidationOperations_ShowTheErrorsObject(string operationId)
    {
        var (name, _, value) = ProblemResponseExamplesOperationTransformer.Example("400", operationId);

        name.ShouldBe("ValidationFailed");
        value["errors"]!["email"].ShouldNotBeNull();
    }

    [Theory]
    [InlineData("GetMe")]
    [InlineData("Logout")]
    [Trait("AC", "US-3/S2")]
    public void ProblemExample_BearerChallenge_HasNoDetailBecauseTheFrameworkWritesNone(string operationId)
    {
        var (_, _, value) = ProblemResponseExamplesOperationTransformer.Example("401", operationId);

        value["detail"].ShouldBeNull();
        value["type"]!.GetValue<string>().ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.2");
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public void ProblemExample_UnknownStatus_IsRejected()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => ProblemResponseExamplesOperationTransformer.Example("418", null));
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public async Task SuccessExamples_LoginOperation_GetsRequestAndResponseExamplesWithPlaceholderTokens()
    {
        var operation = new OpenApiOperation
        {
            OperationId = "Login",
            RequestBody = new OpenApiRequestBody { Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new() } },
            Responses = new OpenApiResponses
            {
                ["200"] = new OpenApiResponse { Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new() } },
            },
        };

        await new SuccessExamplesOperationTransformer().TransformAsync(operation, Context(), TestContext.Current.CancellationToken);

        var request = operation.RequestBody!.Content!["application/json"].Examples!["Example"].Value!;
        request["email"]!.GetValue<string>().ShouldBe("anna.k@example.com");
        var response = operation.Responses!["200"].Content!["application/json"].Examples!["Example"].Value!;
        response["token_type"]!.GetValue<string>().ShouldBe("Bearer");
        response["expires_in"]!.GetValue<int>().ShouldBe(900);
        response["access_token"]!.GetValue<string>().ShouldStartWith("<");
        response["refresh_token"]!.GetValue<string>().ShouldStartWith("<");
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public async Task SuccessExamples_UnknownOperation_IsLeftUntouched()
    {
        var operation = new OpenApiOperation { OperationId = "Other" };

        await new SuccessExamplesOperationTransformer().TransformAsync(operation, Context(), TestContext.Current.CancellationToken);

        operation.RequestBody.ShouldBeNull();
        (operation.Responses ?? []).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "US-3/S2")]
    public async Task SuccessExamples_OperationWithoutOperationId_IsLeftUntouched()
    {
        var operation = new OpenApiOperation();

        await new SuccessExamplesOperationTransformer().TransformAsync(operation, Context(), TestContext.Current.CancellationToken);

        (operation.Responses ?? []).ShouldBeEmpty();
    }
}
