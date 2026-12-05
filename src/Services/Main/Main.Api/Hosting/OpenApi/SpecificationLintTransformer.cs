using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Main.Api.Hosting.OpenApi;

/// <summary>
/// The last document transformer: makes the generated document pass the OpenAPI lint (<c>redocly lint</c>, recommended rules) that
/// guards the published contract files in <c>contracts/openapi</c>. It changes how the document is written down, never what the API does:
/// <list type="bullet">
/// <item>every operation states its security; an anonymous one gets the explicit "no authentication" requirement <c>[{}]</c>;</item>
/// <item>a nullable reference written as <c>oneOf: [{nullable}, $ref]</c> becomes <c>allOf: [$ref]</c> with the referenced type and
/// <c>nullable: true</c> (OpenAPI 3.0 does not allow <c>nullable</c> without <c>type</c>);</item>
/// <item>the problem schemas list the extension members every error answer carries (<c>traceId</c>, the retry times of the codes
/// that have them, and the <c>requestId</c> of <c>match-request-received</c>), so the examples conform to the schema;</item>
/// <item>tags have descriptions, the document has a licence, and server URLs have no trailing slash.</item>
/// </list>
/// </summary>
internal sealed class SpecificationLintTransformer : IOpenApiDocumentTransformer
{
    internal const string LicenseName = "Proprietary - AIAnimalFind diploma project";

    internal static readonly IReadOnlyDictionary<string, string> TagDescriptions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Listings"] = "Lost and Found listings: publish, read, search, edit, close, reopen and delete; the listing photos.",
        ["My listings"] = "The signed-in author's own listings, with the number of new chip matches.",
        ["My account"] = "The signed-in user's own account settings in Main: the choice about e-mails for very likely AI matches.",
        ["Reports"] = "Reports of a listing by a signed-in user (spam, wrong information, inappropriate content).",
        ["ContactRequests"] = "Contact requests between the author of a listing and another user: send, accept, decline, withdraw.",
        ["Moderation"] = "Staff only: the report queue, the staff view of a listing, remove, restore and dismiss reports.",
        ["Matches"] = "Possible matches of a listing: exact microchip matches first, then suggestions of the AI analysis; \"Not my pet\".",
    };

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);

        Apply(document, TagDescriptions);
        return Task.CompletedTask;
    }

    internal static void Apply(OpenApiDocument document, IReadOnlyDictionary<string, string> tagDescriptions)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.Info is not null)
        {
            document.Info.License ??= new OpenApiLicense { Name = LicenseName };
        }

        TrimServerUrls(document);
        DescribeTags(document, tagDescriptions);
        DeclareAnonymousSecurity(document);
        TypeEnumSchemas(document);
        RewriteNullableReferences(document);
        RelaxNullableRequired(document);
        AddProblemExtensions(document);
    }

    /// <summary>
    /// An enum component without a type (the generator writes only <c>enum</c>) gets <c>type: string</c>, and <c>nullable</c> when the enum
    /// lists <c>null</c>: the API writes enums as strings (<c>JsonStringEnumConverter</c>).
    /// </summary>
    private static void TypeEnumSchemas(OpenApiDocument document)
    {
        foreach (var schema in document.Components?.Schemas?.Values.OfType<OpenApiSchema>() ?? [])
        {
            if (schema.Type is null && schema.Enum is { Count: > 0 } values)
            {
                var hasNull = values.Any(value => value is null || value.GetValueKind() == System.Text.Json.JsonValueKind.Null);
                schema.Type = hasNull ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String;
            }
        }
    }

    /// <summary>
    /// A property that may be null is not required: the API leaves null members out of its answers (<c>JsonIgnoreCondition.WhenWritingNull</c>
    /// on the optional members), so listing them as required would contradict every answer and example that omits them.
    /// </summary>
    private static void RelaxNullableRequired(OpenApiDocument document)
    {
        foreach (var schema in document.Components?.Schemas?.Values.OfType<OpenApiSchema>() ?? [])
        {
            if (schema.Required is not { Count: > 0 } required || schema.Properties is not { } properties)
            {
                continue;
            }

            foreach (var name in required.ToList())
            {
                if (properties.TryGetValue(name, out var property) && IsNullable(property))
                {
                    required.Remove(name);
                }
            }
        }
    }

    private static bool IsNullable(IOpenApiSchema schema) =>
        schema.Type is { } type && type.HasFlag(JsonSchemaType.Null)
        || schema.OneOf?.Any(s => s.Type == JsonSchemaType.Null) == true;

    private static void TrimServerUrls(OpenApiDocument document)
    {
        foreach (var server in document.Servers ?? [])
        {
            if (server.Url is { Length: > 1 } url && url.EndsWith('/'))
            {
                server.Url = url.TrimEnd('/');
            }
        }
    }

    private static void DescribeTags(OpenApiDocument document, IReadOnlyDictionary<string, string> tagDescriptions)
    {
        foreach (var tag in document.Tags ?? new HashSet<OpenApiTag>())
        {
            if (tag.Name is { } name && string.IsNullOrEmpty(tag.Description) && tagDescriptions.TryGetValue(name, out var description))
            {
                tag.Description = description;
            }
        }
    }

    private static void DeclareAnonymousSecurity(OpenApiDocument document)
    {
        if (document.Paths is null)
        {
            return;
        }

        foreach (var path in document.Paths.Values)
        {
            if (path.Operations is null)
            {
                continue;
            }

            foreach (var operation in path.Operations.Values)
            {
                if (operation.Security is null || operation.Security.Count == 0)
                {
                    // An empty requirement object: the operation needs no authentication (written as "security": [{}]).
                    operation.Security = [new OpenApiSecurityRequirement()];
                }
            }
        }
    }

    private static void RewriteNullableReferences(OpenApiDocument document)
    {
        var components = document.Components?.Schemas;
        if (components is null)
        {
            return;
        }

        foreach (var schema in components.Values.OfType<OpenApiSchema>())
        {
            Visit(schema, components, document, depth: 0);
        }
    }

    private static void Visit(OpenApiSchema schema, IDictionary<string, IOpenApiSchema> components, OpenApiDocument document, int depth)
    {
        if (depth > 16)
        {
            return;
        }

        if (schema.Properties is { } properties)
        {
            foreach (var name in properties.Keys.ToList())
            {
                if (Rewrite(properties[name], components, document) is { } replacement)
                {
                    properties[name] = replacement;
                }
                else if (properties[name] is OpenApiSchema child)
                {
                    Visit(child, components, document, depth + 1);
                }
            }
        }

        if (schema.Items is { } items)
        {
            if (Rewrite(items, components, document) is { } replacement)
            {
                schema.Items = replacement;
            }
            else if (items is OpenApiSchema child)
            {
                Visit(child, components, document, depth + 1);
            }
        }
    }

    /// <summary>
    /// <c>oneOf: [{type: null}, $ref X]</c> (written in 3.0 as <c>oneOf: [{nullable: true}, $ref]</c>) becomes
    /// <c>{type: X.type, nullable: true, allOf: [$ref X]}</c>; anything else is left alone (<see langword="null"/>).
    /// </summary>
    internal static OpenApiSchema? Rewrite(IOpenApiSchema schema, IDictionary<string, IOpenApiSchema> components, OpenApiDocument document)
    {
        if (schema is not OpenApiSchema { OneOf: { Count: 2 } oneOf } outer)
        {
            return null;
        }

        var reference = oneOf.OfType<OpenApiSchemaReference>().FirstOrDefault();
        var nullMarker = oneOf.OfType<OpenApiSchema>().FirstOrDefault(s => s.Type == JsonSchemaType.Null);
        if (reference?.Reference.Id is not { } id || nullMarker is null || !components.TryGetValue(id, out var target))
        {
            return null;
        }

        var targetType = (target.Type ?? (target.Enum is { Count: > 0 } ? JsonSchemaType.String : JsonSchemaType.Object)) & ~JsonSchemaType.Null;
        return new OpenApiSchema
        {
            Type = targetType | JsonSchemaType.Null,
            AllOf = [new OpenApiSchemaReference(id, document)],
            Description = outer.Description,
            Default = outer.Default,
        };
    }

    private static void AddProblemExtensions(OpenApiDocument document)
    {
        var components = document.Components?.Schemas;
        if (components is null)
        {
            return;
        }

        foreach (var id in new[] { "ProblemDetails", "HttpValidationProblemDetails" })
        {
            if (components.TryGetValue(id, out var problem) && problem is OpenApiSchema { Properties: { } properties })
            {
                properties.TryAdd("traceId", new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Description = "The W3C trace id of the request; it appears in the logs of every service the request passed.",
                });
                properties.TryAdd("availableAgainAt", new OpenApiSchema
                {
                    Type = JsonSchemaType.String | JsonSchemaType.Null,
                    Format = "date-time",
                    Description = "When a refused action may be tried again (contact-request cool-down and daily limit only).",
                });
                properties.TryAdd("requestId", new OpenApiSchema
                {
                    Type = JsonSchemaType.String | JsonSchemaType.Null,
                    Format = "uuid",
                    Description = "The open request the caller should answer instead (match-request-received on a match confirmation only).",
                });
            }
        }
    }
}
