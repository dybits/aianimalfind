using Main.Api.Hosting.OpenApi;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

namespace Main.Api.Hosting;

/// <summary>
/// OpenAPI 3.0 document (<c>/openapi/v1.json</c>) and Scalar UI (<c>/scalar</c>). They are mapped in Development only; in every other
/// environment the routes do not exist (404).
/// </summary>
internal static class OpenApiSetup
{
    public static IServiceCollection AddMainOpenApi(this IServiceCollection services)
    {
        services.AddMainJson();
        services.AddOpenApi(MainDocumentTransformer.Version, Configure);
        return services;
    }

    public static WebApplication MapMainApiDocs(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (!IsDocumentationEnabled(app.Environment))
        {
            return app;
        }

        // AllowAnonymous: Development-only developer documentation; nothing is mapped in other environments.
        app.MapOpenApi().AllowAnonymous();
        app.MapScalarApiReference().AllowAnonymous();

        return app;
    }

    internal static bool IsDocumentationEnabled(IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        return environment.IsDevelopment();
    }

    internal static void Configure(OpenApiOptions options)
    {
        // .NET 10 defaults to OpenAPI 3.1; the project requires 3.0.
        options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;
        options.AddDocumentTransformer<MainDocumentTransformer>();
        options.AddOperationTransformer<BearerSecurityOperationTransformer>();
        options.AddOperationTransformer<MultipartRequestOperationTransformer>();
        options.AddOperationTransformer<PhotoResponseOperationTransformer>();
        options.AddOperationTransformer<ProblemResponseExamplesOperationTransformer>();
        options.AddOperationTransformer<SuccessExamplesOperationTransformer>();
        options.AddOperationTransformer<JsonRequestExamplesOperationTransformer>();
        options.AddOperationTransformer<ResponseHeadersOperationTransformer>();
        options.AddOperationTransformer<QueryParameterDescriptionsOperationTransformer>();
        // Last: write the document so that it passes the OpenAPI lint of the published contract files.
        options.AddDocumentTransformer<SpecificationLintTransformer>();
    }
}
