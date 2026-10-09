using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Auth.Api.Hosting.OpenApi;

/// <summary>
/// Declares the response headers a client has to read: <c>Retry-After</c> on every <c>429</c> and
/// <c>WWW-Authenticate</c> on the <c>401</c> of operations that require a bearer token. Also makes the body of
/// operations that accept an empty body optional and drops the <c>null</c> alternative from its schema.
/// </summary>
internal sealed class ResponseHeadersOperationTransformer : IOpenApiOperationTransformer
{
    internal const string RetryAfter = "Retry-After";
    internal const string WwwAuthenticate = "WWW-Authenticate";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (operation.Responses is not null)
        {
            if (operation.Responses.TryGetValue("429", out var tooMany))
            {
                AddHeader(tooMany, RetryAfter, new OpenApiHeader
                {
                    Description = "Seconds to wait before the next request is accepted.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
                });
            }

            if (operation.Responses.TryGetValue("503", out var unavailable))
            {
                AddHeader(unavailable, RetryAfter, new OpenApiHeader
                {
                    Description = "Seconds to wait before trying again (30).",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
                });
            }

            if (operation.Security is { Count: > 0 } && operation.Responses.TryGetValue("401", out var unauthorized))
            {
                AddHeader(unauthorized, WwwAuthenticate, new OpenApiHeader
                {
                    Description = "The authentication scheme to use: `Bearer`, with an `error` parameter when the token was rejected.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                });
            }
        }

        if (operation.OperationId is "Refresh" or "Logout")
        {
            MakeBodyOptional(operation);
        }

        return Task.CompletedTask;
    }

    private static void AddHeader(IOpenApiResponse response, string name, OpenApiHeader header)
    {
        if (response is OpenApiResponse concrete)
        {
            concrete.Headers ??= new Dictionary<string, IOpenApiHeader>();
            concrete.Headers[name] = header;
        }
    }

    private static void MakeBodyOptional(OpenApiOperation operation)
    {
        if (operation.RequestBody is not OpenApiRequestBody body)
        {
            return;
        }

        body.Required = false;
        if (body.Content is null)
        {
            return;
        }

        foreach (var media in body.Content.Values)
        {
            // A nullable body parameter is generated as oneOf [null, Schema]; the optional body already says "may be absent".
            if (media.Schema?.OneOf is { Count: 2 } alternatives)
            {
                var reference = alternatives.FirstOrDefault(alternative => alternative is OpenApiSchemaReference);
                if (reference is not null)
                {
                    media.Schema = reference;
                }
            }
        }
    }
}
