using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Auth.Api.Hosting.OpenApi;

/// <summary>
/// Adds a named <c>application/problem+json</c> example to the error responses the operation declares
/// (400, 401, 409, 413, 415, 429).
/// </summary>
internal sealed class ProblemResponseExamplesOperationTransformer : IOpenApiOperationTransformer
{
    internal const string ProblemMediaType = "application/problem+json";

    private static readonly FrozenDictionary<string, (string Name, string Title, string Detail)> _examples = new Dictionary<string, (string Name, string Title, string Detail)>
    {
        ["400"] = ("BadRequest", "Bad Request", "The request is malformed or failed validation."),
        ["401"] = ("Unauthorized", "Unauthorized", "Authentication is required or the credentials are invalid."),
        ["409"] = ("Conflict", "Conflict", "The request conflicts with the current state of the resource."),
        ["413"] = ("PayloadTooLarge", "Payload Too Large", "The request body is larger than the allowed limit."),
        ["415"] = ("UnsupportedMediaType", "Unsupported Media Type", "The request content type must be application/json."),
        ["429"] = ("TooManyRequests", "Too Many Requests", "Too many requests. Try again later."),
    }.ToFrozenDictionary();

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (operation.Responses is null)
        {
            return Task.CompletedTask;
        }

        foreach (var (statusCode, (name, title, detail)) in _examples)
        {
            if (!operation.Responses.TryGetValue(statusCode, out var response)
                || response.Content is null
                || !response.Content.TryGetValue(ProblemMediaType, out var mediaType))
            {
                continue;
            }

            mediaType.Examples ??= new Dictionary<string, IOpenApiExample>();
            mediaType.Examples[name] = new OpenApiExample
            {
                Summary = title,
                Value = new JsonObject
                {
                    ["type"] = "about:blank",
                    ["title"] = title,
                    ["status"] = int.Parse(statusCode, CultureInfo.InvariantCulture),
                    ["detail"] = detail,
                    ["traceId"] = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-00",
                },
            };
        }

        return Task.CompletedTask;
    }
}
