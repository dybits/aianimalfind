using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Auth.Api.Hosting.OpenApi;

/// <summary>Sets the document title, version and description and declares the JWT bearer security scheme.</summary>
internal sealed class AuthDocumentTransformer : IOpenApiDocumentTransformer
{
    internal const string Title = "Auth.Api";
    internal const string Version = "v1";
    internal const string BearerSchemeName = "Bearer";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);

        document.Info = new OpenApiInfo
        {
            Title = Title,
            Version = Version,
            Description = "Authentication service of AIAnimalFind: accounts, JWT access tokens and refresh tokens.",
        };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[BearerSchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "JWT access token issued by this service. Send it in the Authorization header as a Bearer token.",
        };

        return Task.CompletedTask;
    }
}
