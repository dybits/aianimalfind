using Main.Api.Features.Listings;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Main.Api.Hosting.OpenApi;

/// <summary>Documents the body of the photo endpoint: a binary <c>image/jpeg</c> stream (the generator sees only a raw stream result).</summary>
internal sealed class PhotoResponseOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (operation.OperationId == GetListingPhotoEndpoint.Name
            && operation.Responses is not null
            && operation.Responses.TryGetValue("200", out var response)
            && response is OpenApiResponse concrete)
        {
            concrete.Description = "The photo as a JPEG image (a new file: it carries no EXIF or GPS metadata).";
            concrete.Content = new Dictionary<string, OpenApiMediaType>
            {
                [GetListingPhotoEndpoint.JpegContentType] = new OpenApiMediaType
                {
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" },
                },
            };
        }

        return Task.CompletedTask;
    }
}
