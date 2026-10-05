using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Auth.Api.Hosting.OpenApi;

/// <summary>
/// Adds the Bearer security requirement and a <c>401</c> response to every operation that requires authorization
/// (endpoint metadata contains <see cref="IAuthorizeData"/> and no <see cref="IAllowAnonymous"/>). The <c>401</c> is an
/// <c>application/problem+json</c> response because the API turns bearer challenges into ProblemDetails.
/// </summary>
internal sealed class BearerSecurityOperationTransformer : IOpenApiOperationTransformer
{
    internal const string ProblemSchemaId = "ProblemDetails";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        if (RequiresAuthorization(context.Description.ActionDescriptor.EndpointMetadata))
        {
            Apply(operation, context.Document);
        }

        return Task.CompletedTask;
    }

    internal static bool RequiresAuthorization(IEnumerable<object>? endpointMetadata)
    {
        if (endpointMetadata is null)
        {
            return false;
        }

        var metadata = endpointMetadata.ToList();
        return metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any();
    }

    internal static void Apply(OpenApiOperation operation, OpenApiDocument? document)
    {
        operation.Security ??= [];
        operation.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference(AuthDocumentTransformer.BearerSchemeName, document)] = [],
        });

        operation.Responses ??= [];
        operation.Responses.TryAdd("401", new OpenApiResponse
        {
            Description = "Missing, invalid or expired access token.",
            Content = new Dictionary<string, OpenApiMediaType>
            {
                [ProblemResponseExamplesOperationTransformer.ProblemMediaType] = new()
                {
                    Schema = new OpenApiSchemaReference(ProblemSchemaId, document),
                },
            },
        });
    }
}
