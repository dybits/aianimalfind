using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Main.Api.Features.ContactRequests;
using Main.Api.Features.Listings;
using Main.Api.Features.Matches;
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
            [SearchListingsEndpoint.Name] = new Dictionary<string, string>
            {
                ["type"] = "Only `Lost` or only `Found` listings.",
                ["species"] = "Only this species: `Dog`, `Cat`, `Bird` or `Other`.",
                ["from"] = "Earliest day the pet was lost or found, `yyyy-MM-dd` (inclusive).",
                ["to"] = "Latest day the pet was lost or found, `yyyy-MM-dd` (inclusive); not before `from`.",
                ["q"] = "Up to 5 words (100 characters); every word must appear in the description, breed, colour or area text.",
                ["lat"] = "Search origin latitude (-90 to 90); give `lat`, `lon` and `radiusKm` together or none.",
                ["lon"] = "Search origin longitude (-180 to 180).",
                ["radiusKm"] = "Search radius in kilometres, 1 to 100.",
                ["sort"] = "`newest` (default) or `distance` (needs the origin).",
                ["page"] = "1-based page number, 1 to 100 (default 1).",
                ["pageSize"] = "Listings per page, 1 to 50 (default 20).",
            }.ToFrozenDictionary(),
            [ContactRequestsEndpoints.EligibilityName] = new Dictionary<string, string>
            {
                ["id"] = "The listing whose author could be asked.",
            }.ToFrozenDictionary(),
            [ContactRequestsEndpoints.ListName] = new Dictionary<string, string>
            {
                ["box"] = "`received` (requests about your listings) or `sent` (requests you made).",
                ["page"] = "1-based page number, 1 to 1000 (default 1); a page holds 20 requests.",
            }.ToFrozenDictionary(),
            [ContactRequestsEndpoints.DetailName] = new Dictionary<string, string>
            {
                ["id"] = "The contact request id.",
            }.ToFrozenDictionary(),
            [ContactRequestsEndpoints.WithdrawName] = new Dictionary<string, string>
            {
                ["id"] = "The contact request id.",
            }.ToFrozenDictionary(),
            [ContactRequestsEndpoints.AcceptName] = new Dictionary<string, string>
            {
                ["id"] = "The contact request id.",
            }.ToFrozenDictionary(),
            [ContactRequestsEndpoints.DeclineName] = new Dictionary<string, string>
            {
                ["id"] = "The contact request id.",
            }.ToFrozenDictionary(),
            [MatchesEndpoints.MatchesName] = new Dictionary<string, string>
            {
                ["id"] = "The listing id (the signed-in user's own Active listing).",
                ["tier"] = "The weakest group of suggestions to include: 0 = the strongest group (30 % and more by default, also when omitted), 1 = adds 20 to 29 %, 2 = adds 10 to 19 %, 3 = adds 5 to 9 %. The valid range follows the configured tier borders (0 to 3 by default); a value outside it answers 400.",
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

            if (operation.OperationId == MatchesEndpoints.MatchesName && parameter.Name == "tier")
            {
                // The endpoint reads the value as text to answer a stable validation code; the document says what it really is.
                parameter.Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.Integer,
                    Minimum = "0",
                    Maximum = "3",
                    Default = JsonValue.Create(0),
                };
                parameter.Example = JsonValue.Create(1);
            }
        }

        return Task.CompletedTask;
    }
}
