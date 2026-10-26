using System.Text.Json.Nodes;
using Main.Api.Features.Listings;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Main.Api.Hosting.OpenApi;

/// <summary>
/// Documents the multipart request of <c>POST /api/listings</c>. The endpoint reads the form itself (exact field names, unknown fields
/// ignored, no value echoed), so the generator sees no body; this transformer writes the field list, the limits and an example.
/// </summary>
internal sealed class MultipartRequestOperationTransformer : IOpenApiOperationTransformer
{
    internal const string MultipartMediaType = "multipart/form-data";
    internal const string ExampleName = "FoundCat";
    internal const string EditExampleName = "ChangeDescription";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (operation.OperationId is not (CreateListingEndpoint.Name or EditListingEndpoint.Name))
        {
            return Task.CompletedTask;
        }

        var edit = operation.OperationId == EditListingEndpoint.Name;

        operation.RequestBody = new OpenApiRequestBody
        {
            Required = true,
            Description =
                "multipart/form-data, at most 30 MB in total. Text fields as listed; the field `photos` may be repeated up to 5 times " +
                "(JPEG, PNG or WebP, each up to 5 MB). Unknown fields are ignored.",
            Content = new Dictionary<string, OpenApiMediaType>
            {
                [MultipartMediaType] = new OpenApiMediaType
                {
                    Schema = Schema(edit),
                    Encoding = new Dictionary<string, OpenApiEncoding>
                    {
                        ["photos"] = new OpenApiEncoding { ContentType = "image/jpeg, image/png, image/webp" },
                    },
                    Examples = new Dictionary<string, IOpenApiExample>
                    {
                        [edit ? EditExampleName : ExampleName] = edit
                            ? new OpenApiExample { Summary = "Change the description, share a phone number and remove one photo (new files are sent as parts named photos)", Value = EditExample() }
                            : new OpenApiExample { Summary = "A Found cat with two photos (the files are sent as parts named photos)", Value = Example() },
                    },
                },
            },
        };

        return Task.CompletedTask;
    }

    private static OpenApiSchema Schema(bool edit)
    {
        var schema = CreateSchema();
        if (edit)
        {
            // A listing keeps its type and species; the edit form carries the row version and the photos to remove instead.
            schema.Required = new HashSet<string> { "version", "occurredOn", "areaText", "latitude", "longitude", "radiusMetres" };
            schema.Properties!.Remove("type");
            schema.Properties.Remove("species");
            schema.Properties["version"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "The row version from the author view of the listing (base64). A version that is no longer current is answered 409 listing-modified." };
            schema.Properties["removePhotoIds"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                MaxItems = 5,
                Description = "Ids of the photos to remove; repeat the field once per photo.",
                Items = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
            };
        }

        return schema;
    }

    private static OpenApiSchema CreateSchema() => new()
    {
        Type = JsonSchemaType.Object,
        Required = new HashSet<string> { "type", "species", "occurredOn", "areaText", "latitude", "longitude", "radiusMetres" },
        Properties = new Dictionary<string, IOpenApiSchema>
        {
            ["type"] = Text("Lost or Found.", "Lost", "Found"),
            ["species"] = Text("Dog, Cat, Bird or Other.", "Dog", "Cat", "Bird", "Other"),
            ["occurredOn"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Format = "date",
                Description = "The day the pet was lost or found (yyyy-MM-dd): not in the future, not older than a year.",
            },
            ["areaText"] = new OpenApiSchema { Type = JsonSchemaType.String, MinLength = 3, MaxLength = 100, Description = "Free-text area, 3 to 100 characters." },
            ["latitude"] = new OpenApiSchema { Type = JsonSchemaType.Number, Description = "Degrees north, -90 to 90, at most 6 decimals." },
            ["longitude"] = new OpenApiSchema { Type = JsonSchemaType.Number, Description = "Degrees east, -180 to 180, at most 6 decimals." },
            ["radiusMetres"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Description = "50 to 10000." },
            ["description"] = new OpenApiSchema { Type = JsonSchemaType.String, MaxLength = 2000, Description = "Up to 2000 characters." },
            ["breed"] = new OpenApiSchema { Type = JsonSchemaType.String, MaxLength = 60, Description = "Up to 60 characters." },
            ["colour"] = new OpenApiSchema { Type = JsonSchemaType.String, MaxLength = 100, Description = "Colour and markings, up to 100 characters." },
            ["size"] = Text("Small, Medium or Large (optional).", "Small", "Medium", "Large"),
            ["chipNumber"] = new OpenApiSchema { Type = JsonSchemaType.String, MaxLength = 23, Description = "Microchip number: letters and digits, up to 23. Shown to the author only." },
            ["collar"] = Text("Yes, No or Unknown (default Unknown).", "Yes", "No", "Unknown"),
            ["sightingOnly"] = new OpenApiSchema { Type = JsonSchemaType.Boolean, Description = "Found listings only: the animal was seen, not taken." },
            ["whereNow"] = Text(
                "Found listings that are not a sighting: where the animal is now (required there). Refused (400 whereNow.not-allowed) for a Lost listing and for a sighting. WithFinder is shown publicly only as \"With the finder\".",
                "WithFinder",
                "Shelter",
                "VetClinic"),
            ["whereNowName"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                MinLength = 2,
                MaxLength = 100,
                Description = "The public name of the shelter or clinic, 2 to 100 characters; required for Shelter and VetClinic, dropped for WithFinder. Not the finder's address.",
            },
            ["showEmail"] = new OpenApiSchema { Type = JsonSchemaType.Boolean, Description = "Show the account email to signed-in users (off by default). Withdrawing it on an edit removes it at once." },
            ["showPhone"] = new OpenApiSchema { Type = JsonSchemaType.Boolean, Description = "Show the phone number to signed-in users (off by default); needs phone." },
            ["phone"] = new OpenApiSchema { Type = JsonSchemaType.String, MaxLength = 16, Description = "7 to 15 digits with an optional leading +. Stored only while showPhone is set." },
            ["photos"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                MaxItems = 5,
                Description = "Up to 5 photos, each up to 5 MB. A Found listing needs at least one.",
                Items = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" },
            },
        },
    };

    private static OpenApiSchema Text(string description, params string[] values) => new()
    {
        Type = JsonSchemaType.String,
        Description = description,
        Enum = [.. values.Select(value => (JsonNode)JsonValue.Create(value)!)],
    };

    private static JsonObject EditExample() => new()
    {
        ["version"] = "AAAAAAAAB9E=",
        ["occurredOn"] = "2026-10-14",
        ["areaText"] = "Vilnius, Antakalnis",
        ["latitude"] = 54.7234,
        ["longitude"] = 25.3321,
        ["radiusMetres"] = 500,
        ["description"] = "Friendly grey cat with a white paw, now at the vet.",
        ["whereNow"] = "VetClinic",
        ["whereNowName"] = "Antakalnis vet clinic",
        ["showPhone"] = true,
        ["phone"] = "+37060000000",
        ["removePhotoIds"] = "a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47",
    };

    private static JsonObject Example() => new()
    {
        ["type"] = "Found",
        ["species"] = "Cat",
        ["occurredOn"] = "2026-10-14",
        ["areaText"] = "Vilnius, Antakalnis",
        ["latitude"] = 54.7234,
        ["longitude"] = 25.3321,
        ["radiusMetres"] = 500,
        ["description"] = "Friendly grey cat with a white paw.",
        ["size"] = "Small",
        ["collar"] = "Unknown",
        ["whereNow"] = "Shelter",
        ["whereNowName"] = "Vilnius city shelter",
    };
}
