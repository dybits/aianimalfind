using Main.Api.Features.ContactRequests;
using Main.Api.Features.Listings;
using Main.Api.Features.Matches;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Main.Api.Hosting.OpenApi;

/// <summary>
/// Declares the response headers a client has to read: <c>Retry-After</c> on every <c>429</c> and <c>503</c>, <c>WWW-Authenticate</c>
/// on the <c>401</c> of operations that require a bearer token, <c>Location</c> on the <c>201</c> of a created listing, and the cache
/// header of a photo.
/// </summary>
internal sealed class ResponseHeadersOperationTransformer : IOpenApiOperationTransformer
{
    internal const string RetryAfter = "Retry-After";
    internal const string WwwAuthenticate = "WWW-Authenticate";
    internal const string Location = "Location";
    internal const string CacheControl = "Cache-Control";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (operation.Responses is null)
        {
            return Task.CompletedTask;
        }

        if (operation.Responses.TryGetValue("429", out var tooMany))
        {
            AddHeader(tooMany, RetryAfter, StringOrInteger("Seconds to wait before the next request is accepted.", integer: true));
        }

        if (operation.Responses.TryGetValue("503", out var unavailable))
        {
            AddHeader(unavailable, RetryAfter, StringOrInteger("Seconds to wait before trying again (30).", integer: true));
        }

        if (operation.Security is { Count: > 0 } && operation.Responses.TryGetValue("401", out var unauthorized))
        {
            AddHeader(unauthorized, WwwAuthenticate, StringOrInteger("The authentication scheme to use: `Bearer`, with an `error` parameter when the token was rejected.", integer: false));
        }

        if (operation.OperationId == CreateListingEndpoint.Name && operation.Responses.TryGetValue("201", out var created))
        {
            AddHeader(created, Location, StringOrInteger("The URL of the new listing: /api/listings/{id}.", integer: false));
        }

        if (operation.OperationId == ContactRequestsEndpoints.CreateName && operation.Responses.TryGetValue("201", out var requested))
        {
            AddHeader(requested, Location, StringOrInteger("The URL of the new request: /api/my/contact-requests/{id}.", integer: false));
        }

        if (operation.OperationId == MatchesEndpoints.ConfirmName && operation.Responses.TryGetValue("201", out var confirmed))
        {
            AddHeader(confirmed, Location, StringOrInteger("The URL of the new request: /api/my/contact-requests/{id}.", integer: false));
        }

        if (operation.OperationId == GetListingPhotoEndpoint.Name && operation.Responses.TryGetValue("200", out var photo))
        {
            AddHeader(photo, CacheControl, StringOrInteger("`private, max-age=300` for the photo of an Active listing, `private, no-store` for the author's photos of other statuses.", integer: false));
        }

        return Task.CompletedTask;
    }

    private static OpenApiHeader StringOrInteger(string description, bool integer) => new()
    {
        Description = description,
        Schema = integer
            ? new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" }
            : new OpenApiSchema { Type = JsonSchemaType.String },
    };

    private static void AddHeader(IOpenApiResponse response, string name, OpenApiHeader header)
    {
        if (response is OpenApiResponse concrete)
        {
            concrete.Headers ??= new Dictionary<string, IOpenApiHeader>();
            concrete.Headers[name] = header;
        }
    }
}
