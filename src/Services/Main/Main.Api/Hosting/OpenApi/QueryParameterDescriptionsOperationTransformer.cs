using System.Collections.Frozen;
using Main.Api.Features.Listings;
using Main.Api.Features.MyListings;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Main.Api.Hosting.OpenApi;

/// <summary>
/// Describes the route and query parameters of the operations (the generator does not carry the XML documentation of a handler
/// parameter into the document): what each parameter means, its limits and its default.
/// </summary>
internal sealed class QueryParameterDescriptionsOperationTransformer : IOpenApiOperationTransformer
{
    private static readonly FrozenDictionary<string, FrozenDictionary<string, string>> _descriptions =
        new Dictionary<string, FrozenDictionary<string, string>>
        {
            [GetListingEndpoint.Name] = new Dictionary<string, string>
            {
                ["id"] = "The listing id.",
            }.ToFrozenDictionary(),
            [GetListingPhotoEndpoint.Name] = new Dictionary<string, string>
            {
                ["id"] = "The listing id.",
                ["photoId"] = "The photo id from the photos list of the listing.",
                ["size"] = "`thumb` (up to 480 px) or `full` (up to 2048 px, the default).",
            }.ToFrozenDictionary(),
            [MyListingsEndpoints.Name] = new Dictionary<string, string>
            {
                ["page"] = "1-based page number, 1 to 1000 (default 1).",
                ["pageSize"] = "Listings per page, 1 to 50 (default 20).",
            }.ToFrozenDictionary(),
        }.ToFrozenDictionary();

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (operation.OperationId is null
            || !_descriptions.TryGetValue(operation.OperationId, out var descriptions)
            || operation.Parameters is null)
        {
            return Task.CompletedTask;
        }

        foreach (var parameter in operation.Parameters.OfType<OpenApiParameter>())
        {
            if (parameter.Name is not null && descriptions.TryGetValue(parameter.Name, out var description))
            {
                parameter.Description = description;
            }
        }

        return Task.CompletedTask;
    }
}
