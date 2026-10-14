using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Main.Api.Hosting.OpenApi;

/// <summary>Sets the document title, version and description and declares the JWT bearer security scheme.</summary>
internal sealed class MainDocumentTransformer : IOpenApiDocumentTransformer
{
    internal const string Title = "Main.Api";
    internal const string Version = "v1";
    internal const string BearerSchemeName = "Bearer";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);

        document.Info = new OpenApiInfo
        {
            Title = Title,
            Version = Version,
            Description = "Core service of AIAnimalFind: Lost and Found pet listings with photos, location and contact opt-in.",
        };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[BearerSchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "JWT access token issued by the Auth service (/api/auth/login). Send it in the Authorization header as a Bearer token.",
        };

        return Task.CompletedTask;
    }
}
